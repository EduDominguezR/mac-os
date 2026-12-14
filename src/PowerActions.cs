using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    internal enum PowerKind { Lock, Suspend, Restart, Shutdown, Logoff }

    // Frontera con el sistema: las pruebas instalan una implementacion falsa y nunca tocan
    // LockWorkStation, SetSuspendState ni ExitWindowsEx.
    internal interface IPowerBackend
    {
        bool Lock();
        bool Suspend();
        bool Restart();
        bool Shutdown();
        bool Logoff();
        bool SleepSupported { get; }
    }

    sealed class WindowsPowerBackend : IPowerBackend
    {
        const uint EWX_LOGOFF = 0x00000000, EWX_SHUTDOWN = 0x00000001, EWX_REBOOT = 0x00000002, EWX_POWEROFF = 0x00000008;
        const uint TOKEN_ADJUST_PRIVILEGES = 0x0020, TOKEN_QUERY = 0x0008;
        const int SE_PRIVILEGE_ENABLED = 0x00000002;
        const int ERROR_NOT_ALL_ASSIGNED = 1300;

        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] struct TOKEN_PRIVILEGES { public int Count; public LUID Luid; public int Attributes; }

        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, IntPtr output, int outputSize);
        [DllImport("user32.dll", SetLastError = true)] static extern bool ExitWindowsEx(uint flags, uint reason);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string system, string name, out LUID luid);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES state,
            int length, IntPtr previous, IntPtr returned);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        public bool Lock() { return LockWorkStation(); }

        // Solo pide suspension: hibernate=false, force=false, disableWakeEvent=false.
        public bool Suspend() { return SetSuspendState(false, false, false); }

        public bool Restart() { return Exit(EWX_REBOOT); }
        public bool Shutdown() { return Exit(EWX_POWEROFF | EWX_SHUTDOWN); }
        public bool Logoff() { return Exit(EWX_LOGOFF); }

        // S3 o suspension moderna (AoAc). Offset 5 y 20 del SYSTEM_POWER_CAPABILITIES.
        public bool SleepSupported
        {
            get
            {
                IntPtr buffer = Marshal.AllocHGlobal(256);
                try
                {
                    if (CallNtPowerInformation(4, IntPtr.Zero, 0, buffer, 256) != 0) return true;
                    return Marshal.ReadByte(buffer, 5) != 0 || Marshal.ReadByte(buffer, 20) != 0;
                }
                catch { return true; }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }

        static bool Exit(uint flags)
        {
            if (!ShutdownPrivilege()) return false;
            return ExitWindowsEx(flags, 0);
        }

        static bool ShutdownPrivilege()
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token)) return false;
                var state = new TOKEN_PRIVILEGES { Count = 1, Attributes = SE_PRIVILEGE_ENABLED };
                if (!LookupPrivilegeValue(null, "SeShutdownPrivilege", out state.Luid)) return false;
                if (!AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero)) return false;
                return Marshal.GetLastWin32Error() != ERROR_NOT_ALL_ASSIGNED;
            }
            catch { return false; }
            finally { if (token != IntPtr.Zero) CloseHandle(token); }
        }
    }

    // Unica ruta para Bloquear, Suspender, Reiniciar, Apagar y Cerrar sesion.
    static class PowerActions
    {
        public static Func<bool> Diag;
        public static Func<bool> Light;
        internal static IPowerBackend Backend;
        // Las pruebas sustituyen confirmacion y mensajes; nunca se muestran dialogos reales.
        internal static Func<string, bool> Confirm = null;
        internal static Action<string> Message = null;
        static string lastKind;
        static long lastAt;

        static IPowerBackend Engine { get { return Backend ?? (Backend = new WindowsPowerBackend()); } }

        static void Log(string message)
        {
            if (Diag != null && Diag()) Program.Log(message);
        }

        internal static bool CanSuspend() { return Engine.SleepSupported; }

        internal static bool Request(PowerKind kind, Action closeUi)
        {
            long now = Stopwatch.GetTimestamp();
            string key = kind.ToString();
            // Doble clic o Enter repetido: misma accion en menos de 1,5 s no se repite.
            if (key == lastKind && now - lastAt < Stopwatch.Frequency * 3 / 2) return false;

            if (kind == PowerKind.Suspend && !Engine.SleepSupported)
            {
                Show("Este equipo no admite suspensión (S3 ni suspensión moderna).\n\n" +
                    "No se envió la orden para evitar que Windows hiberne o apague el equipo.");
                return false;
            }

            if ((kind == PowerKind.Restart || kind == PowerKind.Shutdown || kind == PowerKind.Logoff) &&
                !ConfirmAction(kind)) return false;

            bool ok;
            DateTime started = DateTime.Now;
            try
            {
                if (closeUi != null) closeUi();
                switch (kind)
                {
                    case PowerKind.Lock: ok = Engine.Lock(); break;
                    case PowerKind.Suspend: ok = Engine.Suspend(); break;
                    case PowerKind.Restart: ok = Engine.Restart(); break;
                    case PowerKind.Shutdown: ok = Engine.Shutdown(); break;
                    default: ok = Engine.Logoff(); break;
                }
            }
            catch (Exception ex) { Log(ex.ToString()); ok = false; }

            // Si el equipo se suspendio y volvio, la llamada puede devolver false tras un tiempo.
            if (kind == PowerKind.Suspend && !ok && (DateTime.Now - started).TotalMilliseconds > 1500)
                ok = true;
            if (!ok)
            {
                Show("No se pudo " + Label(kind) + ". El equipo no ha cambiado de estado.");
                return false;
            }
            Log(key + " ok");
            lastKind = key;
            lastAt = Stopwatch.GetTimestamp();
            return true;
        }

        static string Label(PowerKind kind)
        {
            switch (kind)
            {
                case PowerKind.Lock: return "bloquear la pantalla";
                case PowerKind.Suspend: return "suspender el equipo";
                case PowerKind.Restart: return "reiniciar el equipo";
                case PowerKind.Shutdown: return "apagar el equipo";
                default: return "cerrar la sesión";
            }
        }

        static bool ConfirmAction(PowerKind kind)
        {
            if (Confirm != null) return Confirm(Label(kind));
            bool light = Light != null && Light();
            string action = kind == PowerKind.Restart ? "Reiniciar" :
                kind == PowerKind.Shutdown ? "Apagar" : "Cerrar sesión";
            string text = kind == PowerKind.Restart
                ? "Se reiniciará el equipo.\n\nGuarda tu trabajo: Windows pedirá a las aplicaciones abiertas que lo guarden. " +
                  "Si alguna lo impide, Windows mostrará su aviso habitual."
                : kind == PowerKind.Shutdown
                ? "Se apagará el equipo.\n\nGuarda tu trabajo: Windows pedirá a las aplicaciones abiertas que lo guarden. " +
                  "Si alguna lo impide, Windows mostrará su aviso habitual."
                : "Se cerrará la sesión de Windows.\n\nGuarda tu trabajo antes de continuar.";
            string title = kind == PowerKind.Restart ? "Reiniciar el equipo" :
                kind == PowerKind.Shutdown ? "Apagar el equipo" : "Cerrar sesión";
            return Prompt(title, text, action, light);
        }

        static void Show(string text)
        {
            var message = Message;
            if (message != null) { message(text); return; }
            try { MessageBox.Show(text, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            catch { }
        }

        static bool Prompt(string title, string text, string action, bool light)
        {
            using (var dialog = new PowerPrompt(title, text, action, light))
                return dialog.ShowDialog() == DialogResult.OK;
        }

#if PERF_TEST
        internal static void ResetForTest()
        {
            Backend = null;
            Confirm = null;
            Message = null;
            lastKind = null;
            lastAt = 0;
        }
#endif

        // Dialogo de confirmacion de la app: Cancelar es el boton por defecto y Escape cancela.
        sealed class PowerPrompt : Form
        {
            internal PowerPrompt(string title, string text, string action, bool light)
            {
                Text = title;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterScreen;
                MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
                BackColor = Ui.Window(light);
                ForeColor = Ui.Text(light);
                ClientSize = new Size(440, 210);
                var label = new Label
                {
                    Text = text, AutoSize = false, UseMnemonic = false,
                    Bounds = new Rectangle(22, 20, 396, 118), ForeColor = Ui.Text(light),
                    Font = new Font(UiFont.Reg, 12.5f, FontStyle.Regular, GraphicsUnit.Pixel)
                };
                var cancel = new Button
                {
                    Text = "Cancelar", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.System,
                    Bounds = new Rectangle(244, 158, 84, 30)
                };
                var accept = new Button
                {
                    Text = action, DialogResult = DialogResult.OK, FlatStyle = FlatStyle.System,
                    Bounds = new Rectangle(338, 158, 84, 30)
                };
                Controls.Add(label);
                Controls.Add(cancel);
                Controls.Add(accept);
                AcceptButton = cancel;   // Enter sobre Cancelar
                CancelButton = cancel;   // Escape cancela
                ActiveControl = cancel;  // El foco empieza en Cancelar
            }
        }
    }
}
