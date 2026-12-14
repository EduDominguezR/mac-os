using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace MacDock
{
    static class SavedWifi
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct InterfaceInfo
        {
            public Guid Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct AvailableNetwork
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
            public uint SsidLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Ssid;
            public int BssType;
            public uint Bssids, Connectable, Reason, PhyCount;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public uint[] PhyTypes;
            public uint MorePhy, Signal, Security, Auth, Cipher;
            public uint Flags;
            public uint Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Notification
        {
            public uint Source, Code;
            public Guid Interface;
            public uint DataSize;
            public IntPtr Data;
        }

        delegate void NotificationCallback(ref Notification data, IntPtr context);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Connection
        {
            public int Mode;
            [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
            public IntPtr Ssid, BssidList;
            public int BssType;
            public uint Flags;
        }

        [DllImport("wlanapi.dll")] static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern uint WlanRegisterNotification(IntPtr handle, uint source, int ignoreDuplicate,
            NotificationCallback callback, IntPtr context, IntPtr reserved, out uint previous);
        [DllImport("wlanapi.dll")] static extern uint WlanScan(IntPtr handle, ref Guid id, IntPtr ssid, IntPtr data, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern uint WlanGetAvailableNetworkList(IntPtr handle, ref Guid id, uint flags,
            IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr data);
        [DllImport("wlanapi.dll")] static extern uint WlanConnect(IntPtr handle, ref Guid id, ref Connection connection, IntPtr reserved);

        internal sealed class Profile
        {
            internal Guid Adapter;
            internal string Name, ProfileName;
            internal uint Signal;
            internal bool Connected;
        }

        static void Check(uint result)
        {
            if (result != 0) throw new System.ComponentModel.Win32Exception(unchecked((int)result));
        }

        internal static List<Profile> Read(System.Threading.CancellationToken token, Action<string, uint> diagnostic = null)
        {
            var result = new Dictionary<string, Profile>(StringComparer.Ordinal);
            if (token.IsCancellationRequested) return new List<Profile>();
            IntPtr handle = IntPtr.Zero, interfaces = IntPtr.Zero;
            var completed = new Dictionary<Guid, uint>();
            NotificationCallback notify = (ref Notification data, IntPtr _) =>
            {
                if (data.Source != 8 || (data.Code != 7 && data.Code != 8)) return;
                uint status = data.Code == 7 ? 0u : data.DataSize >= 4 && data.Data != IntPtr.Zero
                    ? unchecked((uint)Marshal.ReadInt32(data.Data)) : 1u;
                lock (completed) completed[data.Interface] = status;
            };
            uint previous;
            bool registered = false;
            try
            {
                uint negotiated;
                Check(Trace(diagnostic, "WlanOpenHandle", WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle)));
                Check(Trace(diagnostic, "WlanEnumInterfaces", WlanEnumInterfaces(handle, IntPtr.Zero, out interfaces)));
                if (interfaces == IntPtr.Zero) return new List<Profile>();
                int count = Math.Min(64, Marshal.ReadInt32(interfaces));
                int stride = Marshal.SizeOf(typeof(InterfaceInfo));
                Check(Trace(diagnostic, "WlanRegisterNotification", WlanRegisterNotification(handle, 8, 0, notify,
                    IntPtr.Zero, IntPtr.Zero, out previous)));
                registered = true;
                var pending = new List<Guid>();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < count && !token.IsCancellationRequested; i++)
                {
                    var item = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(interfaces, 8 + i * stride), typeof(InterfaceInfo));
                    uint scan = Trace(diagnostic, "WlanScan", WlanScan(handle, ref item.Id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero));
                    if (scan == 5) Check(scan);
                    if (scan == 0) pending.Add(item.Id);
                }
                foreach (var id in pending)
                {
                    uint status = 1460;
                    while (!token.IsCancellationRequested && clock.ElapsedMilliseconds < 4000)
                    {
                        lock (completed) { if (completed.TryGetValue(id, out status)) break; }
                        status = 1460;
                        System.Threading.Thread.Sleep(50);
                    }
                    Trace(diagnostic, "WLAN_NOTIFICATION_ACM_SCAN", status);
                    if (status == 5) Check(status);
                }
                for (int i = 0; i < count && !token.IsCancellationRequested; i++)
                {
                    var item = (InterfaceInfo)Marshal.PtrToStructure(IntPtr.Add(interfaces, 8 + i * stride), typeof(InterfaceInfo));
                    IntPtr networks = IntPtr.Zero;
                    try
                    {
                        uint error = Trace(diagnostic, "WlanGetAvailableNetworkList",
                            WlanGetAvailableNetworkList(handle, ref item.Id, 0, IntPtr.Zero, out networks));
                        if (error != 0)
                        {
                            if (error == 5 || count == 1) Check(error);
                            continue;
                        }
                        if (networks == IntPtr.Zero) continue;
                        int total = Math.Min(512, Marshal.ReadInt32(networks));
                        int networkStride = Marshal.SizeOf(typeof(AvailableNetwork));
                        for (int j = 0; j < total && !token.IsCancellationRequested; j++)
                        {
                            var n = (AvailableNetwork)Marshal.PtrToStructure(IntPtr.Add(networks, 8 + j * networkStride), typeof(AvailableNetwork));
                            if (n.SsidLength == 0 || n.SsidLength > 32) continue;
                            string key = Convert.ToBase64String(n.Ssid, 0, (int)n.SsidLength);
                            string name = System.Text.Encoding.UTF8.GetString(n.Ssid, 0, (int)n.SsidLength).Trim('\0').Trim();
                            if (name.Length == 0) continue;
                            Profile row;
                            if (!result.TryGetValue(key, out row))
                                result.Add(key, row = new Profile { Name = name });
                            bool connected = (n.Flags & 1) != 0;
                            bool hasProfile = (n.Flags & 2) != 0 && !string.IsNullOrEmpty(n.Profile);
                            if (hasProfile && (row.ProfileName == null || connected || !row.Connected && n.Signal >= row.Signal))
                            { row.Adapter = item.Id; row.ProfileName = n.Profile; }
                            row.Connected |= connected;
                            row.Signal = Math.Max(row.Signal, Math.Min(100u, n.Signal));
                        }
                    }
                    finally { if (networks != IntPtr.Zero) WlanFreeMemory(networks); }
                }
            }
            finally
            {
                if (registered) Trace(diagnostic, "Anular WLAN", WlanRegisterNotification(handle, 0, 0, null,
                    IntPtr.Zero, IntPtr.Zero, out previous));
                if (interfaces != IntPtr.Zero) WlanFreeMemory(interfaces);
                if (handle != IntPtr.Zero) Trace(diagnostic, "WlanCloseHandle", WlanCloseHandle(handle, IntPtr.Zero));
                GC.KeepAlive(notify);
            }
            return new List<Profile>(result.Values);
        }

        static uint Trace(Action<string, uint> diagnostic, string call, uint status)
        {
            if (diagnostic != null) diagnostic(call, status);
            return status;
        }

        internal static bool LocationDenied()
        {
            const string key = @"\SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";
            return IsLocationDenied("HKEY_CURRENT_USER" + key) || IsLocationDenied("HKEY_LOCAL_MACHINE" + key);
        }

        static bool IsLocationDenied(string key)
        {
            return string.Equals(Registry.GetValue(key, "Value", null) as string, "Deny", StringComparison.OrdinalIgnoreCase);
        }

        internal static void Connect(Profile profile)
        {
            IntPtr handle = IntPtr.Zero;
            try
            {
                uint negotiated;
                Check(WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle));
                var adapter = profile.Adapter;
                var connection = new Connection { Mode = 0, Profile = profile.ProfileName, BssType = 3 };
                Check(WlanConnect(handle, ref adapter, ref connection, IntPtr.Zero));
            }
            finally { if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero); }
        }
    }

    // Interruptores reales del Centro de Control: Wi-Fi, Bluetooth, Compartir en proximidad y No molestar.
    // Adaptado del Centro de Control de MacDock (MIT). Ver LICENSE.
    // Wi-Fi y Bluetooth usan la API oficial de Windows (Windows.Devices.Radios), cargada por reflexion
    // para seguir compilando con el csc de .NET Framework que trae Windows, sin dependencias.
    // Las lecturas se cachean 5-8 s y se reintenta la inicializacion cada 30 s si Windows la bloquea.
    static class SysToggles
    {
        public const int WiFi = 1, Bluetooth = 3;          // Windows.Devices.Radios.RadioKind
        const int StateOn = 1, StateOff = 2;               // Windows.Devices.Radios.RadioState

        static readonly object Lock = new object();
        static bool initDone, initOk, initRunning;
        static DateTime initAt = DateTime.MinValue;
        static Type radioT, accessT, stateT;
        static MethodInfo asTaskOp;

        // cache de lecturas (5 s antenas, 8 s nombres)
        static int wifiCache = -2, btCache = -2;
        static DateTime wifiAt = DateTime.MinValue, btAt = DateTime.MinValue;
        static string wifiName; static DateTime wifiNameAt = DateTime.MinValue;
        static List<string> btNames; static DateTime btNamesAt = DateTime.MinValue;
        static bool dndOk = true;
        static DateTime dndRetryAt = DateTime.MinValue;

        static bool Init()
        {
            lock (Lock)
            {
                if (initOk) return true;
                // si fallo (modo avion, servicio lento...), reintentar cada 30 s
                if (initRunning) return false;
                if (initDone && (DateTime.Now - initAt).TotalSeconds < 30) return false;
                initDone = true; initAt = DateTime.Now; initRunning = true;
            }
            bool ok = false;
            // El Await (hasta 5 s) no puede ejecutarse con Lock: GetDnd y los demas no deben esperar.
            try
            {
                radioT = Type.GetType("Windows.Devices.Radios.Radio, Windows, ContentType=WindowsRuntime", true);
                accessT = Type.GetType("Windows.Devices.Radios.RadioAccessStatus, Windows, ContentType=WindowsRuntime", true);
                stateT = Type.GetType("Windows.Devices.Radios.RadioState, Windows, ContentType=WindowsRuntime", true);
                var rt = Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
                asTaskOp = FindAsTask(rt.GetType("System.WindowsRuntimeSystemExtensions"));
                if (asTaskOp == null) throw new InvalidOperationException("AsTask no disponible");
                Await(radioT.GetMethod("RequestAccessAsync").Invoke(null, null), accessT);
                ok = true;
            }
            catch (Exception ex) { Program.Log(ex); }
            lock (Lock) { initOk = ok; initAt = DateTime.Now; initRunning = false; }
            return ok;
        }

        // Sin Linq: solo hay un metodo AsTask generico con un parametro IAsyncOperation<T>.
        static MethodInfo FindAsTask(Type t)
        {
            foreach (var m in t.GetMethods())
            {
                if (m.Name != "AsTask" || !m.IsGenericMethod) continue;
                var ps = m.GetParameters();
                if (ps.Length == 1 && ps[0].ParameterType.Name == "IAsyncOperation`1") return m;
            }
            return null;
        }

        static object Await(object op, Type resultType)
        {
            var t = (Task)asTaskOp.MakeGenericMethod(resultType).Invoke(null, new[] { op });
            if (!t.Wait(5000)) return null;
            return t.GetType().GetProperty("Result").GetValue(t, null);
        }

        static object FindRadio(int kind)
        {
            var listT = typeof(IReadOnlyList<>).MakeGenericType(radioT);
            var radios = Await(radioT.GetMethod("GetRadiosAsync").Invoke(null, null), listT) as IEnumerable;
            if (radios == null) return null;
            var kindProp = radioT.GetProperty("Kind");
            foreach (var r in radios) if (Convert.ToInt32(kindProp.GetValue(r, null)) == kind) return r;
            return null;
        }

        // -1 = este equipo no lo tiene (o Windows no deja leerlo), 0 = apagado, 1 = encendido.
        // El resultado se cachea 5 s: el panel puede refrescarse sin castigar las APIs.
        public static int GetRadio(int kind)
        {
            bool wifi = kind == WiFi;
            int cached = wifi ? wifiCache : btCache;
            DateTime at = wifi ? wifiAt : btAt;
            if (cached != -2 && (DateTime.Now - at).TotalMilliseconds < 5000) return cached;
            int value;
            try
            {
                if (!Init()) return -1;
                var r = FindRadio(kind);
                if (r == null) value = -1;
                else value = Convert.ToInt32(radioT.GetProperty("State").GetValue(r, null)) == StateOn ? 1 : 0;
            }
            catch (Exception ex) { Program.Log(ex); value = -1; }
            if (wifi) { wifiCache = value; wifiAt = DateTime.Now; }
            else { btCache = value; btAt = DateTime.Now; }
            return value;
        }

        public static bool SetRadio(int kind, bool on)
        {
            try
            {
                if (!Init()) return false;
                var r = FindRadio(kind);
                if (r == null) return false;
                var op = radioT.GetMethod("SetStateAsync").Invoke(r, new[] { Enum.ToObject(stateT, on ? StateOn : StateOff) });
                var res = Await(op, accessT);
                bool ok = res != null && Convert.ToInt32(res) == 1;   // RadioAccessStatus.Allowed
                if (kind == WiFi) { wifiCache = -2; wifiAt = DateTime.MinValue; }
                else { btCache = -2; btAt = DateTime.MinValue; }
                return ok;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }

        // ---- Nombre de la red Wi-Fi y aparatos Bluetooth conectados ----
        // Con Windows.Networking no hace falta el permiso de ubicacion que exige netsh en Windows 11 24H2.
        static Type WinRt(string name)
        {
            return Type.GetType(name + ", Windows, ContentType=WindowsRuntime", true);
        }

        public static string GetWifiName()
        {
            if (wifiName != null && (DateTime.Now - wifiNameAt).TotalMilliseconds < 8000) return wifiName;
            string found = null;
            try
            {
                var niT = WinRt("Windows.Networking.Connectivity.NetworkInformation");
                var cpT = WinRt("Windows.Networking.Connectivity.ConnectionProfile");
                var profiles = new List<object>();
                var inet = niT.GetMethod("GetInternetConnectionProfile").Invoke(null, null);
                if (inet != null) profiles.Add(inet);
                var all = niT.GetMethod("GetConnectionProfiles").Invoke(null, null) as IEnumerable;
                if (all != null) foreach (var p in all) profiles.Add(p);
                foreach (var p in profiles)
                {
                    if (!(bool)cpT.GetProperty("IsWlanConnectionProfile").GetValue(p, null)) continue;
                    if (Convert.ToInt32(cpT.GetMethod("GetNetworkConnectivityLevel").Invoke(p, null)) == 0) continue;
                    string ssid = null;
                    try
                    {
                        var det = cpT.GetProperty("WlanConnectionProfileDetails").GetValue(p, null);
                        if (det != null) ssid = (string)det.GetType().GetMethod("GetConnectedSsid").Invoke(det, null);
                    }
                    catch (Exception ex) { Program.Log(ex); }
                    if (string.IsNullOrEmpty(ssid)) ssid = (string)cpT.GetProperty("ProfileName").GetValue(p, null);
                    if (!string.IsNullOrEmpty(ssid)) { found = ssid; break; }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            wifiName = found; wifiNameAt = DateTime.Now;
            return found;
        }

        public static List<string> GetBluetoothConnected()
        {
            if (btNames != null && (DateTime.Now - btNamesAt).TotalMilliseconds < 8000) return new List<string>(btNames);
            var names = new List<string>();
            try
            {
                if (!Init()) return names;
                var diT = WinRt("Windows.Devices.Enumeration.DeviceInformation");
                var colT = WinRt("Windows.Devices.Enumeration.DeviceInformationCollection");
                var find = diT.GetMethod("FindAllAsync", new[] { typeof(string) });
                string[] kinds = { "Windows.Devices.Bluetooth.BluetoothDevice", "Windows.Devices.Bluetooth.BluetoothLEDevice" };
                foreach (var devName in kinds)
                {
                    var devT = WinRt(devName);
                    var stT = WinRt("Windows.Devices.Bluetooth.BluetoothConnectionStatus");
                    var sel = (string)devT.GetMethod("GetDeviceSelectorFromConnectionStatus").Invoke(null, new[] { Enum.ToObject(stT, 1) });
                    var res = Await(find.Invoke(null, new object[] { sel }), colT) as IEnumerable;
                    if (res == null) continue;
                    foreach (var d in res)
                    {
                        var n = (string)diT.GetProperty("Name").GetValue(d, null);
                        if (!string.IsNullOrEmpty(n) && !names.Contains(n)) names.Add(n);
                    }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            btNames = names; btNamesAt = DateTime.Now;
            return new List<string>(names);
        }

        internal sealed class PairedBluetooth
        {
            internal string Name;
            internal bool? Connected;
            internal DeviceGlyph Glyph;
        }

        internal static List<PairedBluetooth> ReadPairedBluetooth(System.Threading.CancellationToken token)
        {
            var list = new List<PairedBluetooth>();
            if (token.IsCancellationRequested) return list;
            if (!Init()) throw new InvalidOperationException("Bluetooth no está disponible.");
            var info = WinRt("Windows.Devices.Enumeration.DeviceInformation");
            var collection = WinRt("Windows.Devices.Enumeration.DeviceInformationCollection");
            var kind = WinRt("Windows.Devices.Enumeration.DeviceInformationKind");
            var find = info.GetMethod("FindAllAsync", new[] { typeof(string), typeof(IEnumerable<string>), kind });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string connectedKey = "System.Devices.Aep.IsConnected";
            const string addressKey = "System.Devices.Aep.DeviceAddress";
            foreach (string api in new[] { "BluetoothDevice", "BluetoothLEDevice" })
            {
                if (token.IsCancellationRequested) return list;
                var type = WinRt("Windows.Devices.Bluetooth." + api);
                var selector = (string)type.GetMethod("GetDeviceSelectorFromPairingState").Invoke(null, new object[] { true });
                var results = Await(find.Invoke(null, new object[] { selector, new[] { connectedKey, addressKey },
                    Enum.ToObject(kind, 5) }), collection) as IEnumerable;
                if (results == null) throw new InvalidOperationException("Windows no devolvió los dispositivos Bluetooth emparejados.");
                try
                {
                    foreach (var item in results)
                    {
                        try
                        {
                            if (token.IsCancellationRequested) return list;
                            string name = (string)info.GetProperty("Name").GetValue(item, null);
                            if (string.IsNullOrEmpty(name)) continue;
                            string id = (string)info.GetProperty("Id").GetValue(item, null);
                            bool? connected = null;
                            var props = info.GetProperty("Properties").GetValue(item, null);
                            try
                            {
                                var values = props as IEnumerable<KeyValuePair<string,object>>;
                                if (values != null)
                                    foreach (var pair in values)
                                    {
                                        if (pair.Key == connectedKey && pair.Value is bool) connected = (bool)pair.Value;
                                        if (pair.Key == addressKey && pair.Value is string && ((string)pair.Value).Length != 0) id = (string)pair.Value;
                                    }
                            }
                            finally { ReleaseProjected(props); }
                            if (id == null || !seen.Add(id)) continue;
                            list.Add(new PairedBluetooth { Name = name, Connected = connected, Glyph = BluetoothGlyph(name) });
                        }
                        finally { ReleaseProjected(item); }
                    }
                }
                finally { ReleaseProjected(results); }
            }
            return list;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BluetoothSearch
        {
            public int Size;
            public int Authenticated, Remembered, Unknown, Connected, Inquiry;
            public byte Timeout;
            public IntPtr Radio;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BluetoothTime
        {
            public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct BluetoothDevice
        {
            public int Size;
            public ulong Address;
            public uint Class;
            public int Connected, Remembered, Authenticated;
            public BluetoothTime LastSeen, LastUsed;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)] public string Name;
        }

        [DllImport("bthprops.cpl", SetLastError = true)] static extern IntPtr BluetoothFindFirstDevice(ref BluetoothSearch search, ref BluetoothDevice device);
        [DllImport("bthprops.cpl", SetLastError = true)] static extern bool BluetoothFindNextDevice(IntPtr handle, ref BluetoothDevice device);
        [DllImport("bthprops.cpl", SetLastError = true)] static extern bool BluetoothFindDeviceClose(IntPtr handle);

        static readonly object inquiryGate = new object();

        internal static List<PairedBluetooth> ReadNearbyBluetooth(System.Threading.CancellationToken token, Action<string, int> diagnostic = null)
        {
            var list = new List<PairedBluetooth>();
            while (!token.IsCancellationRequested)
            {
                if (System.Threading.Monitor.TryEnter(inquiryGate, 50))
                {
                    try { if (!token.IsCancellationRequested) DiscoverBluetooth(token, diagnostic, list); }
                    finally { System.Threading.Monitor.Exit(inquiryGate); }
                    break;
                }
            }
            return list;
        }

        static void DiscoverBluetooth(System.Threading.CancellationToken token, Action<string, int> diagnostic, List<PairedBluetooth> list)
        {
            var search = new BluetoothSearch { Size = Marshal.SizeOf(typeof(BluetoothSearch)), Unknown = 1, Inquiry = 1, Timeout = 4 };
            var device = new BluetoothDevice { Size = Marshal.SizeOf(typeof(BluetoothDevice)) };
            // Windows finishes the blocking inquiry itself; closing the drawer prevents further enumeration and publication.
            IntPtr handle = BluetoothFindFirstDevice(ref search, ref device);
            int status = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            if (diagnostic != null) diagnostic("BluetoothFindFirstDevice", status);
            if (handle == IntPtr.Zero)
            {
                if (status != 259 && status != 1168) throw new System.ComponentModel.Win32Exception(status);
                return;
            }
            try
            {
                var seen = new HashSet<ulong>();
                while (!token.IsCancellationRequested)
                {
                    if (device.Authenticated == 0 && device.Remembered == 0 && seen.Add(device.Address))
                    {
                        string name = string.IsNullOrWhiteSpace(device.Name) ? "Dispositivo sin nombre" : device.Name;
                        list.Add(new PairedBluetooth { Name = name, Connected = device.Connected != 0, Glyph = BluetoothGlyph(name) });
                    }
                    bool more = BluetoothFindNextDevice(handle, ref device);
                    status = more ? 0 : Marshal.GetLastWin32Error();
                    if (diagnostic != null) diagnostic("BluetoothFindNextDevice", status);
                    if (!more) break;
                }
            }
            finally
            {
                status = BluetoothFindDeviceClose(handle) ? 0 : Marshal.GetLastWin32Error();
                if (diagnostic != null) diagnostic("BluetoothFindDeviceClose", status);
            }
        }

        static DeviceGlyph BluetoothGlyph(string name)
        {
            name = name.ToLowerInvariant();
            if (name.Contains("headphone") || name.Contains("headset") || name.Contains("auricular") || name.Contains("airpods")) return DeviceGlyph.Headset;
            if (name.Contains("keyboard") || name.Contains("teclado")) return DeviceGlyph.Keyboard;
            if (name.Contains("mouse") || name.Contains("ratón")) return DeviceGlyph.Mouse;
            return DeviceGlyph.Device;
        }

        static void ReleaseProjected(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        // ---- Compartir en proximidad (Configuracion > Sistema > Compartir en proximidad) ----
        const string CdpKey = @"Software\Microsoft\Windows\CurrentVersion\CDP";
        const string NearShareValue = "NearShareChannelUserAuthzPolicy";

        // Solo hay control si Windows ya publica NearShareChannelUserAuthzPolicy; no se inventa la clave.
        public static bool NearShareAvailable
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(CdpKey))
                        return k != null && k.GetValue(NearShareValue) != null;
                }
                catch { return false; }
            }
        }

        public static bool GetNearShare()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(CdpKey))
                    return k != null && Convert.ToInt32(k.GetValue(NearShareValue, 0)) > 0;
            }
            catch { return false; }
        }

        // Encendido = "Solo mis dispositivos"; se escribe unicamente el valor oficial de Windows.
        public static bool SetNearShare(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(CdpKey, true))
                {
                    if (k == null || k.GetValue(NearShareValue) == null) return false;
                    k.SetValue(NearShareValue, on ? 1 : 0, RegistryValueKind.DWord);
                }
                return GetNearShare() == on;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }

        // ---- No molestar / Enfoque ----
        // Estado que Windows publica para "No molestar" (WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED).
        // 0 = apagado, 1 = solo prioridad (lo que activa el boton de No molestar).
        [DllImport("ntdll.dll")] static extern int NtQueryWnfStateData(ref ulong name, IntPtr typeId, IntPtr scope, out uint changeStamp, byte[] buf, ref uint size);
        [DllImport("ntdll.dll")] static extern int NtUpdateWnfStateData(ref ulong name, byte[] buf, int len, IntPtr typeId, IntPtr scope, uint matchingStamp, int checkStamp);
        const ulong QuietHours = 0x0D83063EA3BF1C75UL;

        public static bool DndAvailable { get { return dndOk; } }

        public static bool GetDnd()
        {
            if (!dndOk && DateTime.Now < dndRetryAt) return false;
            try
            {
                ulong n = QuietHours; uint stamp; var buf = new byte[4]; uint size = 4;
                int rc = NtQueryWnfStateData(ref n, IntPtr.Zero, IntPtr.Zero, out stamp, buf, ref size);
                if (rc != 0 || size < 1) { dndOk = false; dndRetryAt = DateTime.Now.AddSeconds(30); return false; }
                dndOk = true;
                return buf[0] != 0;
            }
            catch { dndOk = false; dndRetryAt = DateTime.Now.AddSeconds(30); return false; }
        }

        // Se lee de vuelta: si Windows no cambia el estado, el boton se oculta en el panel.
        public static bool SetDnd(bool on)
        {
            try
            {
                ulong n = QuietHours; var buf = new byte[] { (byte)(on ? 1 : 0), 0, 0, 0 };
                if (NtUpdateWnfStateData(ref n, buf, 4, IntPtr.Zero, IntPtr.Zero, 0, 0) != 0) return false;
                bool now = GetDnd();
                if (now != on) { dndOk = false; dndRetryAt = DateTime.Now.AddSeconds(30); return false; }
                return true;
            }
            catch (Exception ex) { Program.Log(ex); return false; }
        }
    }
}
