using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    interface IBatteryProvider
    {
        string Name { get; }
        IEnumerable<DeviceBattery> Scan();
    }

    sealed class DeviceBattery
    {
        public readonly string Id, Nombre, Tipo, Nivel, Origen;
        public readonly int? Porcentaje;
        public readonly bool? EstaCargando;
        public readonly DateTime FechaLectura;

        public DeviceBattery(string id, string nombre, string tipo, int? porcentaje, string nivel, bool? cargando, string origen)
        {
            Id = id; Nombre = nombre; Tipo = tipo; Nivel = nivel; Origen = origen;
            Porcentaje = porcentaje.HasValue ? (int?)Math.Max(0, Math.Min(100, porcentaje.Value)) : null;
            EstaCargando = cargando;
            FechaLectura = DateTime.UtcNow;
        }
    }

    sealed class BatteryHub : IDisposable
    {
        internal static readonly IBatteryProvider[] Providers = { new PnpBatteryProvider() };
        const int TimeoutMs = 2000;
        readonly object gate = new object();
        readonly IBatteryProvider[] providers;
        bool scanning, again;
        volatile bool disposed;
        IList<DeviceBattery> snapshot = Array.AsReadOnly(new DeviceBattery[0]);
        internal event Action Changed;
        internal IList<DeviceBattery> Snapshot { get { lock (gate) return snapshot; } }

        internal BatteryHub(IBatteryProvider[] providers)
        {
            this.providers = providers;
            Refresh();
        }

        internal void Refresh()
        {
            lock (gate)
            {
                if (disposed || providers.Length == 0) return;
                if (scanning) { again = true; return; }
                scanning = true;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (!disposed)
                {
                    var readings = Scan(providers, () => disposed, error => { if (!disposed) Program.Log(error); });
                    lock (gate)
                    {
                        if (disposed) return;
                        snapshot = readings;
                        if (Changed != null) Changed();
                        if (!again) { scanning = false; return; }
                        again = false;
                    }
                }
            });
        }

        static IList<DeviceBattery> Scan(IBatteryProvider[] providers, Func<bool> cancelled, Action<string> error)
        {
            var found = new Dictionary<string, DeviceBattery>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in providers)
            {
                if (cancelled()) break;
                var clock = Stopwatch.StartNew();
                try
                {
                    // shortcut: el plazo se comprueba entre lecturas; un proveedor bloqueante debe limitar su propia espera.
                    using (var scan = provider.Scan().GetEnumerator())
                        while (!cancelled() && clock.ElapsedMilliseconds < TimeoutMs && scan.MoveNext())
                        {
                            if (cancelled() || clock.ElapsedMilliseconds >= TimeoutMs) break;
                            var reading = scan.Current;
                            if (reading == null || string.IsNullOrWhiteSpace(reading.Id)) continue;
                            DeviceBattery previous;
                            if (!found.TryGetValue(reading.Id, out previous) ||
                                !previous.Porcentaje.HasValue && reading.Porcentaje.HasValue)
                                found[reading.Id] = reading;
                        }
                    if (!cancelled() && clock.ElapsedMilliseconds >= TimeoutMs)
                        error(provider.Name + ": tiempo de lectura agotado.");
                }
                catch (Exception ex) { if (!cancelled()) error(provider.Name + ": " + ex.Message); }
            }
            return new List<DeviceBattery>(found.Values).AsReadOnly();
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                snapshot = null;
                Changed = null;
            }
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(uint processId);

        internal static int Probe()
        {
            AttachConsole(uint.MaxValue);
            if (Providers.Length == 0)
                Console.WriteLine("BatteryHub: no hay proveedores habilitados.");
            var errors = new List<string>();
            var readings = Scan(Providers, () => false, errors.Add);
            foreach (string error in errors) Console.Error.WriteLine(error);
            foreach (var d in readings)
                Console.WriteLine("{0}: {1} ({2}), batería: {3}", d.Origen, d.Nombre, d.Id,
                    d.Porcentaje.HasValue ? d.Porcentaje.Value + "%" : d.Nivel ?? "sin lectura actualizada");
            if (Providers.Length != 0 && readings.Count == 0)
                Console.WriteLine("BatteryHub: ningún periférico con lectura.");
            return errors.Count == 0 ? 0 : 1;
        }
    }
}
