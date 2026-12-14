using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace MacDock
{
    sealed class PnpBatteryProvider : IBatteryProvider
    {
        const uint Present = 0x100, BufferSmall = 0x1a;
        static readonly PropertyKey Battery = new PropertyKey("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
        static readonly PropertyKey Container = new PropertyKey("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C", 2);
        static readonly PropertyKey FriendlyName = new PropertyKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 14);
        static readonly PropertyKey Description = new PropertyKey("A45C254E-DF1C-4EFD-8020-67D146A850E0", 2);

        [StructLayout(LayoutKind.Sequential)]
        struct PropertyKey
        {
            public Guid Format;
            public uint Id;
            public PropertyKey(string format, uint id) { Format = new Guid(format); Id = id; }
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_Device_ID_List_SizeW(out uint size, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, uint size, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern uint CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, [Out] byte[] data,
            ref uint size, uint flags);
        [DllImport("cfgmgr32.dll")]
        static extern uint CM_MapCrToWin32Err(uint result, uint fallback);

        public string Name { get { return "Bluetooth (PnP)"; } }

        public IEnumerable<DeviceBattery> Scan()
        {
            var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var readings = new Dictionary<string, DeviceBattery>(StringComparer.OrdinalIgnoreCase);
            var data = new byte[512];
            foreach (string id in PresentIds())
            {
                if (!id.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) &&
                    !id.StartsWith("BTHLE\\", StringComparison.OrdinalIgnoreCase) &&
                    !id.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase)) continue;
                uint node;
                if (CM_Locate_DevNodeW(out node, id, 0) != 0) continue;
                int length = Read(node, Battery, 3, data);
                int? percent = length == 1 && data[0] <= 100 ? (int?)data[0] : null;
                bool root = id.StartsWith("BTHENUM\\DEV_", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith("BTHLE\\DEV_", StringComparison.OrdinalIgnoreCase);
                if (!root && !percent.HasValue) continue;
                string stableId = StableId(node, id, data);
                string name = ReadName(node, FriendlyName, data) ?? ReadName(node, Description, data) ?? "Periférico Bluetooth";
                if (root) roots[stableId] = name;
                if (percent.HasValue && !readings.ContainsKey(stableId))
                    readings.Add(stableId, new DeviceBattery(stableId, name, Kind(id, name), percent, null, null, Name));
            }
            foreach (var pair in roots)
            {
                DeviceBattery reading;
                if (readings.TryGetValue(pair.Key, out reading)) readings.Remove(pair.Key);
                yield return new DeviceBattery(pair.Key, pair.Value, reading == null || reading.Tipo == "Bluetooth" ?
                    Kind("", pair.Value) : reading.Tipo,
                    reading == null ? null : reading.Porcentaje, null, null, Name);
            }
            foreach (var reading in readings.Values) yield return reading;
        }

        static string Kind(string node, string name)
        {
            string label = name.ToLowerInvariant();
            if (label.Contains("mouse") || label.Contains("ratón")) return "Ratón";
            if (label.Contains("keyboard") || label.Contains("teclado")) return "Teclado";
            if (label.Contains("gamepad") || label.Contains("xbox") || label.Contains("dualsense") ||
                label.Contains("controller") || label.Contains("mando")) return "Mando";
            if (label.Contains("headphone") || label.Contains("headset") || label.Contains("earbuds") ||
                label.Contains("auricular") || node.IndexOf("0000111e", StringComparison.OrdinalIgnoreCase) >= 0 ||
                node.IndexOf("0000111f", StringComparison.OrdinalIgnoreCase) >= 0) return "Auriculares";
            return "Bluetooth";
        }

        static string StableId(uint node, string id, byte[] data)
        {
            if (Read(node, Container, 13, data) == 16)
            {
                var bytes = new byte[16];
                Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
                var container = new Guid(bytes);
                if (container != Guid.Empty) return "container:" + container.ToString("D");
            }
            return "pnp:" + id;
        }

        static string ReadName(uint node, PropertyKey key, byte[] data)
        {
            int length = Read(node, key, 18, data);
            if (length < 2 || (length & 1) != 0) return null;
            string text = Encoding.Unicode.GetString(data, 0, length).TrimEnd('\0').Trim();
            return text.Length == 0 ? null : text;
        }

        static int Read(uint node, PropertyKey key, uint expectedType, byte[] data)
        {
            uint type, size = (uint)data.Length;
            return CM_Get_DevNode_PropertyW(node, ref key, out type, data, ref size, 0) == 0 &&
                type == expectedType && size <= data.Length ? (int)size : 0;
        }

        static IEnumerable<string> PresentIds()
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint size;
                Check(CM_Get_Device_ID_List_SizeW(out size, null, Present));
                if (size > 1048576) throw new InvalidOperationException("Lista PnP demasiado grande.");
                var buffer = new char[size];
                uint result = CM_Get_Device_ID_ListW(null, buffer, size, Present);
                if (result == BufferSmall) continue;
                Check(result);
                int start = 0, end;
                while (start < buffer.Length && (end = Array.IndexOf(buffer, '\0', start)) > start)
                {
                    if (end - start >= 6 && buffer[start] == 'B' && buffer[start + 1] == 'T' && buffer[start + 2] == 'H')
                        yield return new string(buffer, start, end - start);
                    start = end + 1;
                }
                yield break;
            }
            Check(BufferSmall);
        }

        static void Check(uint result)
        {
            if (result != 0) throw new Win32Exception((int)CM_MapCrToWin32Err(result, 31));
        }
    }
}
