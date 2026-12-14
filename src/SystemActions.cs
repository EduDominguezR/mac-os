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
        internal static void Suspend() { PowerActions.Request(PowerKind.Suspend, null); }
        internal static void Lock() { PowerActions.Request(PowerKind.Lock, null); }

        internal static void Restart() { PowerActions.Request(PowerKind.Restart, null); }

        internal static void Shutdown() { PowerActions.Request(PowerKind.Shutdown, null); }

        internal static void SignOut() { PowerActions.Request(PowerKind.Logoff, null); }

        internal static void OpenControlCenter(float scale, bool light, Point anchor, Rectangle screen, Action toggleTheme)
        {
            ControlCenter.Toggle(scale, light, anchor, screen, true, toggleTheme);
        }
    }
}
