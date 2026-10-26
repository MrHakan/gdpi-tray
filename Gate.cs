using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GdpiTray
{
    /// <summary>
    /// Per-application gate in front of goodbyedpi.exe.
    ///
    /// goodbyedpi opens its WinDivert handles at priority 0. The gate captures the
    /// same outbound packets earlier (priority 1000) and decides per packet:
    ///  - selected app:  re-inject through the gate handle, so the packet continues
    ///                   to lower priorities and goodbyedpi processes it as usual;
    ///  - anything else: re-inject through a send-only handle at the lowest
    ///                   priority. The driver skips every handle whose priority is
    ///                   >= the injecting handle's, so goodbyedpi never sees it.
    /// goodbyedpi itself stays unmodified.
    /// </summary>
    internal sealed class Gate
    {
        const short GatePriority = 1000;
        const int ErrorNoData = 232;
        const int ErrorInvalidHandle = 6;
        const int ErrorOperationAborted = 995;

        static readonly long FlowIdleTcp = Stopwatch.Frequency * 120;
        static readonly long FlowIdleUdp = Stopwatch.Frequency * 30;
        static readonly long RetryUnknown = Stopwatch.Frequency;
        static readonly long PruneInterval = Stopwatch.Frequency * 15;

        sealed class Flow
        {
            public string Owner;
            public long LastSeen;
            public long RetryAt;
            public bool Counted;
        }

        readonly string filter;
        readonly Dictionary<ConnKey, Flow> flows = new Dictionary<ConnKey, Flow>();
        readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly ConnectionOwners owners = new ConnectionOwners();
        volatile HashSet<string> targets;
        IntPtr divert = WinDivert.InvalidHandle;
        IntPtr bypass = WinDivert.InvalidHandle;
        Thread thread;
        volatile bool stopping;
        long nextPrune;
        long toEngine, direct;

        /// <summary>Raised on the gate thread when packet capture fails unexpectedly.</summary>
        public event Action<string> Faulted;

        public Gate(string filter, IEnumerable<string> targetNames)
        {
            this.filter = filter;
            SetTargets(targetNames);
        }

        public long PacketsToEngine => Interlocked.Read(ref toEngine);
        public long PacketsDirect => Interlocked.Read(ref direct);

        public void SetTargets(IEnumerable<string> names)
        {
            targets = new HashSet<string>(names.Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Connections of an app that were handed to goodbyedpi since the gate started.</summary>
        public int ConnectionCount(string name)
        {
            lock (counts)
                return counts.TryGetValue(name, out int n) ? n : 0;
        }

        public void Start()
        {
            divert = WinDivert.WinDivertOpen(filter, WinDivert.LayerNetwork, GatePriority, 0);
            if (divert == WinDivert.InvalidHandle)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            bypass = WinDivert.WinDivertOpen("false", WinDivert.LayerNetwork, WinDivert.PriorityLowest, WinDivert.FlagSendOnly);
            if (bypass == WinDivert.InvalidHandle)
            {
                int err = Marshal.GetLastWin32Error();
                WinDivert.WinDivertClose(divert);
                divert = WinDivert.InvalidHandle;
                throw new Win32Exception(err);
            }

            thread = new Thread(Run) { IsBackground = true, Name = "gate", Priority = ThreadPriority.AboveNormal };
            thread.Start();
        }

        public void Stop()
        {
            stopping = true;
            IntPtr h = divert;
            // Recv-only shutdown: packets already queued are still drained and re-sent.
            if (h != WinDivert.InvalidHandle)
                WinDivert.WinDivertShutdown(h, WinDivert.ShutdownRecv);
            thread?.Join(3000);
            CloseHandles();
            owners.Dispose();
        }

        void CloseHandles()
        {
            IntPtr d = Interlocked.Exchange(ref divert, WinDivert.InvalidHandle);
            IntPtr b = Interlocked.Exchange(ref bypass, WinDivert.InvalidHandle);
            if (d != WinDivert.InvalidHandle)
                WinDivert.WinDivertClose(d);
            if (b != WinDivert.InvalidHandle)
                WinDivert.WinDivertClose(b);
        }

        unsafe void Run()
        {
            IntPtr packet = Marshal.AllocHGlobal(WinDivert.MaxPacket);
            IntPtr addr = Marshal.AllocHGlobal(WinDivert.AddressSize);
            IntPtr gateHandle = divert, bypassHandle = bypass;
            string fault = null;
            try
            {
                while (true)
                {
                    if (!WinDivert.WinDivertRecv(gateHandle, packet, WinDivert.MaxPacket, out uint len, addr))
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (stopping || err == ErrorNoData || err == ErrorInvalidHandle || err == ErrorOperationAborted)
                            break;
                        if (err == 122) // oversized packet, cannot happen with a 64K buffer
                            continue;
                        fault = new Win32Exception(err).Message + " (" + err + ")";
                        break;
                    }

                    bool engine;
                    try
                    {
                        engine = IsTarget((byte*)packet, (int)len);
                    }
                    catch (Exception)
                    {
                        engine = false;
                    }

                    if (engine)
                    {
                        WinDivert.WinDivertSend(gateHandle, packet, len, out _, addr);
                        Interlocked.Increment(ref toEngine);
                    }
                    else
                    {
                        WinDivert.WinDivertSend(bypassHandle, packet, len, out _, addr);
                        Interlocked.Increment(ref direct);
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(packet);
                Marshal.FreeHGlobal(addr);
            }

            if (fault != null && !stopping)
            {
                // Never leave a capturing handle without a reader: traffic would stall.
                CloseHandles();
                Faulted?.Invoke(fault);
            }
        }

        unsafe bool IsTarget(byte* p, int len)
        {
            HashSet<string> current = targets;
            if (current.Count == 0 || !TryParse(p, len, out ConnKey key))
                return false;

            long now = Stopwatch.GetTimestamp();
            if (now >= nextPrune)
                Prune(now);

            if (!flows.TryGetValue(key, out Flow flow))
            {
                flow = new Flow();
                flows[key] = flow;
                Resolve(flow, key, now);
            }
            else if (flow.Owner == null && now >= flow.RetryAt)
            {
                Resolve(flow, key, now);
            }
            flow.LastSeen = now;

            if (flow.Owner == null || !current.Contains(flow.Owner))
                return false;
            if (!flow.Counted)
            {
                flow.Counted = true;
                lock (counts)
                    counts[flow.Owner] = (counts.TryGetValue(flow.Owner, out int n) ? n : 0) + 1;
            }
            return true;
        }

        void Resolve(Flow flow, in ConnKey key, long now)
        {
            flow.Owner = owners.FindOwner(key);
            flow.RetryAt = now + RetryUnknown;
        }

        void Prune(long now)
        {
            nextPrune = now + PruneInterval;
            var stale = new List<ConnKey>();
            foreach (var kv in flows)
            {
                long idle = kv.Key.IsUdp ? FlowIdleUdp : FlowIdleTcp;
                if (now - kv.Value.LastSeen > idle)
                    stale.Add(kv.Key);
            }
            foreach (ConnKey k in stale)
                flows.Remove(k);
            owners.PruneNames();
        }

        /// <summary>Extracts the flow key of an outbound IPv4/IPv6 TCP or UDP packet.</summary>
        internal static unsafe bool TryParse(byte* p, int len, out ConnKey key)
        {
            key = default;
            if (len < 20)
                return false;

            int proto, l4;
            ulong hi = 0, lo;
            switch (p[0] >> 4)
            {
                case 4:
                    l4 = (p[0] & 0xF) * 4;
                    if (l4 < 20)
                        return false;
                    proto = p[9];
                    lo = *(uint*)(p + 16);
                    break;
                case 6:
                    if (len < 40)
                        return false;
                    proto = p[6];
                    l4 = 40;
                    // Hop-by-hop, routing and destination options headers.
                    for (int i = 0; i < 4 && (proto == 0 || proto == 43 || proto == 60); i++)
                    {
                        if (len < l4 + 8)
                            return false;
                        proto = p[l4];
                        l4 += (p[l4 + 1] + 1) * 8;
                    }
                    hi = *(ulong*)(p + 24);
                    lo = *(ulong*)(p + 32);
                    break;
                default:
                    return false;
            }
            if (len < l4 + 4)
                return false;

            ushort src = (ushort)(p[l4] << 8 | p[l4 + 1]);
            ushort dst = (ushort)(p[l4 + 2] << 8 | p[l4 + 3]);
            bool v6 = p[0] >> 4 == 6;
            if (proto == 6)
                key = new ConnKey(v6 ? ConnKey.Tcp6 : ConnKey.Tcp4, hi, lo, src, dst);
            else if (proto == 17)
                key = new ConnKey(v6 ? ConnKey.Udp6 : ConnKey.Udp4, 0, 0, src, 0);
            else
                return false;
            return true;
        }

        /// <summary>
        /// Builds the gate filter from goodbyedpi's arguments so that it captures the
        /// outbound packets goodbyedpi can modify: TCP data to 80/443 (plus any --port),
        /// limited the same way --max-payload limits goodbyedpi, and QUIC Initial
        /// packets for -q. Inbound traffic is not gated; the modern modes (-5..-9)
        /// only read it.
        /// </summary>
        public static string BuildFilter(string args)
        {
            var ports = new SortedSet<int> { 80, 443 };
            int maxPayload = 0;
            List<string> tokens = SplitArgs(args);
            for (int i = 0; i < tokens.Count; i++)
            {
                string t = tokens[i];
                if (t.Length == 2 && t[0] == '-' && t[1] >= '5' && t[1] <= '9')
                    maxPayload = 1200;
                else if (t == "--max-payload")
                    maxPayload = 1200;
                else if (t.StartsWith("--max-payload=") && int.TryParse(t.Substring(14), out int mp))
                    maxPayload = mp;
                else if (t == "--port" && i + 1 < tokens.Count && int.TryParse(tokens[i + 1], out int port) && port > 0 && port < 65536)
                    ports.Add(port);
                else if (t.StartsWith("--port=") && int.TryParse(t.Substring(7), out int port2) && port2 > 0 && port2 < 65536)
                    ports.Add(port2);
            }

            var sb = new StringBuilder("outbound and !impostor and !loopback and ((tcp and tcp.Ack and tcp.PayloadLength > 0 and (");
            sb.Append(string.Join(" or ", ports.Select(p => "tcp.DstPort == " + p)));
            sb.Append(')');
            if (maxPayload > 0)
            {
                // Same expression goodbyedpi uses for --max-payload.
                sb.Append(" and (tcp.PayloadLength < ").Append(maxPayload)
                  .Append(" or tcp.Payload32[0] == 0x47455420 or tcp.Payload32[0] == 0x504F5354")
                  .Append(" or (tcp.Payload[0] == 0x16 and tcp.Payload[1] == 0x03 and tcp.Payload[2] <= 0x03))");
            }
            sb.Append(") or (udp and udp.DstPort == 443 and udp.PayloadLength >= 1200")
              .Append(" and udp.Payload[0] >= 0xC0 and udp.Payload32[1b] == 0x01))");
            return sb.ToString();
        }

        internal static List<string> SplitArgs(string args)
        {
            var list = new List<string>();
            var cur = new StringBuilder();
            bool quoted = false, any = false;
            foreach (char c in args ?? "")
            {
                if (c == '"')
                {
                    quoted = !quoted;
                    any = true;
                }
                else if (char.IsWhiteSpace(c) && !quoted)
                {
                    if (any)
                        list.Add(cur.ToString());
                    cur.Clear();
                    any = false;
                }
                else
                {
                    cur.Append(c);
                    any = true;
                }
            }
            if (any)
                list.Add(cur.ToString());
            return list;
        }
    }
}
