using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    // Acciones del menu del sistema compartidas por la barra, el Dock y Ajustes.
    static class SystemActions
    {
        internal static void StartMenu() { N.PressKeys(0x5B); }
        internal static void About() { Process.Start("ms-settings:about"); }
        internal static void WindowsSettings() { Process.Start("ms-settings:"); }
        internal static void TaskManager() { Process.Start("taskmgr.exe"); }
        internal static void Suspend() { PowerActions.Suspend(); }
        internal static void Lock() { N.PressKeys(0x5B, 0x4C); }

        internal static bool Confirm(string what)
        {
            return MessageBox.Show("¿Seguro que quieres " + what + "? Guarda tu trabajo antes.", "MacDock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        internal static void Restart()
        {
            if (Confirm("reiniciar")) Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }

        internal static void Shutdown()
        {
            if (Confirm("apagar")) Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }

        internal static void SignOut()
        {
            if (Confirm("cerrar sesión")) Process.Start(new ProcessStartInfo("shutdown.exe", "/l") { CreateNoWindow = true, UseShellExecute = false });
        }

        internal static void OpenControlCenter(float scale, bool light, Point anchor, Rectangle screen, Action toggleTheme)
        {
            ControlCenter.Toggle(scale, light, anchor, screen, true, toggleTheme);
        }
    }
}
