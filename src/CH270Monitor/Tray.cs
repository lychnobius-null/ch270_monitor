using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

static class Tray
{
    static void OpenFolder(object sender, EventArgs args)
    {
        try {
            using (Process.Start(new ProcessStartInfo(Log.Root) {
                UseShellExecute = true, Verb = "open"
            })) { }
        } catch (Exception e) {
            Log.Write("Open folder: " + e.Message);
            MessageBox.Show(e.Message, "CH270Monitor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    internal static ContextMenu Menu(EventWaitHandle stop)
    {
        var menu = new ContextMenu();
        menu.MenuItems.Add("打开所在目录", OpenFolder);
        menu.MenuItems.Add("-");
        menu.MenuItems.Add("退出", delegate { stop.Set(); });
        return menu;
    }

    internal static void Run(EventWaitHandle stop, Action monitor)
    {
        Application.EnableVisualStyles();
        using (var dispatcher = new Control())
        using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
        using (var menu = Menu(stop))
        using (var tray = new NotifyIcon {
            Text = "CH270Monitor", Icon = icon, ContextMenu = menu
        }) {
            // Keep sensor and USB work off the STA thread, even while the menu is open.
            dispatcher.CreateControl();
            Exception failure = null;
            var worker = new Thread(delegate() {
                try { monitor(); }
                catch (Exception e) { failure = e; }
                finally { dispatcher.BeginInvoke(new Action(Application.ExitThread)); }
            });
            tray.Visible = true;
            worker.Start();
            try { Application.Run(); }
            finally {
                tray.Visible = false;
                stop.Set();
                worker.Join();
            }
            if (failure != null) throw new InvalidOperationException(failure.Message, failure);
        }
    }
}
