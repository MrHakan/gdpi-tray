using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace GdpiTray
{
    /// <summary>
    /// Identifies one outbound flow as seen from the local side. For TCP it is
    /// local port + remote address/port; for UDP only the local port, because
    /// the UDP owner table has no remote half.
    /// </summary>
    internal readonly struct ConnKey : IEquatable<ConnKey>
    {
        public const byte Tcp4 = 0, Tcp6 = 1, Udp4 = 2, Udp6 = 3;

        public readonly ulong Hi, Lo;   // remote address, raw network-order bytes
        public readonly uint Ports;     // local port << 16 | remote port
        public readonly byte Kind;

        public ConnKey(byte kind, ulong hi, ulong lo, ushort localPort, ushort remotePort)
        {
            Kind = kind;
            Hi = hi;
            Lo = lo;
            Ports = (uint)localPort << 16 | remotePort;
        }

        public ushort LocalPort => (ushort)(Ports >> 16);
        public ushort RemotePort => (ushort)Ports;
        public bool IsUdp => Kind >= Udp4;

        public bool Equals(ConnKey o) => Hi == o.Hi && Lo == o.Lo && Ports == o.Ports && Kind == o.Kind;
        public override bool Equals(object obj) => obj is ConnKey k && Equals(k);

        public override int GetHashCode()
        {
            unchecked
            {
                ulong h = Hi * 0x9E3779B97F4A7C15UL ^ Lo;
                h = h * 0x9E3779B97F4A7C15UL ^ Ports;
                return (int)(h ^ h >> 32) ^ Kind;
            }
        }

        /// <summary>The same IPv4 flow as it appears in the IPv6 table of a dual-stack socket (::ffff:a.b.c.d).</summary>
        public ConnKey AsMappedV6()
        {
            byte kind = Kind == Tcp4 ? Tcp6 : Udp6;
            ulong lo = IsUdp ? 0 : (ulong)(uint)Lo << 32 | 0xFFFF0000UL;
            return new ConnKey(kind, 0, lo, LocalPort, RemotePort);
        }
    }

    /// <summary>
    /// Maps flows to owning process names using the iphlpapi owner tables.
    /// Tables are re-read only on a miss, i.e. once per new connection.
    /// Not thread-safe: used from the gate thread only.
    /// </summary>
    internal sealed class ConnectionOwners : IDisposable
    {
        sealed class Snapshot
        {
            public readonly Dictionary<ConnKey, int> Map = new Dictionary<ConnKey, int>();
        }

        struct NameEntry
        {
            public string Name;
            public long Expires;
        }

        static readonly long NameTtl = Stopwatch.Frequency * 5;

        readonly Snapshot[] tables = { new Snapshot(), new Snapshot(), new Snapshot(), new Snapshot() };
        readonly Dictionary<int, NameEntry> names = new Dictionary<int, NameEntry>();
        IntPtr buffer;
        int bufferSize;

        /// <summary>Executable file name (e.g. "Discord.exe") owning the flow, or null.</summary>
        public string FindOwner(in ConnKey key)
        {
            bool found = TryGetPid(key, out int pid);
            if (!found && (key.Kind == ConnKey.Tcp4 || key.Kind == ConnKey.Udp4))
                found = TryGetPid(key.AsMappedV6(), out pid);
            return found ? GetName(pid) : null;
        }

        bool TryGetPid(in ConnKey key, out int pid)
        {
            Snapshot s = tables[key.Kind];
            if (s.Map.TryGetValue(key, out pid))
                return true;
            Refresh(key.Kind);
            return s.Map.TryGetValue(key, out pid);
        }

        public string GetName(int pid)
        {
            if (pid == 0 || pid == 4)
                return "System";
            long now = Stopwatch.GetTimestamp();
            if (names.TryGetValue(pid, out NameEntry e) && now < e.Expires)
                return e.Name;
            string path = Kernel32.GetProcessPath(pid);
            string name = path != null ? Path.GetFileName(path) : null;
            names[pid] = new NameEntry { Name = name, Expires = now + NameTtl };
            return name;
        }

        public void PruneNames()
        {
            long now = Stopwatch.GetTimestamp();
            var dead = new List<int>();
            foreach (var kv in names)
                if (now >= kv.Value.Expires)
                    dead.Add(kv.Key);
            foreach (int pid in dead)
                names.Remove(pid);
        }

        unsafe void Refresh(byte kind)
        {
            bool tcp = kind == ConnKey.Tcp4 || kind == ConnKey.Tcp6;
            bool v6 = kind == ConnKey.Tcp6 || kind == ConnKey.Udp6;
            Dictionary<ConnKey, int> map = tables[kind].Map;
            map.Clear();

            byte* table = (byte*)ReadTable(tcp, v6 ? IpHlp.AF_INET6 : IpHlp.AF_INET);
            if (table == null)
                return;
            int count = *(int*)table;
            byte* row = table + 4;

            for (int i = 0; i < count; i++)
            {
                switch (kind)
                {
                    case ConnKey.Tcp4: // MIB_TCPROW_OWNER_PID, 24 bytes
                        map[new ConnKey(kind, 0, *(uint*)(row + 12), Port(row + 8), Port(row + 16))] = *(int*)(row + 20);
                        row += 24;
                        break;
                    case ConnKey.Tcp6: // MIB_TCP6ROW_OWNER_PID, 56 bytes
                        map[new ConnKey(kind, *(ulong*)(row + 24), *(ulong*)(row + 32), Port(row + 20), Port(row + 44))] = *(int*)(row + 52);
                        row += 56;
                        break;
                    case ConnKey.Udp4: // MIB_UDPROW_OWNER_PID, 12 bytes
                        map[new ConnKey(kind, 0, 0, Port(row + 4), 0)] = *(int*)(row + 8);
                        row += 12;
                        break;
                    default: // MIB_UDP6ROW_OWNER_PID, 28 bytes
                        map[new ConnKey(kind, 0, 0, Port(row + 20), 0)] = *(int*)(row + 24);
                        row += 28;
                        break;
                }
            }
        }

        // Ports are stored in network byte order in the low word of a DWORD.
        static unsafe ushort Port(byte* p) => (ushort)(p[0] << 8 | p[1]);

        IntPtr ReadTable(bool tcp, int af)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int size = bufferSize;
                uint rc = tcp
                    ? IpHlp.GetExtendedTcpTable(buffer, ref size, false, af, IpHlp.TCP_TABLE_OWNER_PID_ALL, 0)
                    : IpHlp.GetExtendedUdpTable(buffer, ref size, false, af, IpHlp.UDP_TABLE_OWNER_PID, 0);
                if (rc == 0)
                    return buffer;
                if (rc != 122) // ERROR_INSUFFICIENT_BUFFER
                    return IntPtr.Zero;
                if (buffer != IntPtr.Zero)
                    Marshal.FreeHGlobal(buffer);
                bufferSize = size + 16 * 1024;
                buffer = Marshal.AllocHGlobal(bufferSize);
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                bufferSize = 0;
            }
        }
    }
}
