using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class DeckSleep
{
    const string Key = @"Software\DeckSleep";
    const string Startup = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Prefix = "DeckSleep XL - ";
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckSleep");
    static readonly string App = Path.Combine(Home, "DeckSleep.exe");
    static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
    static string device;
    static NotifyIcon tray;
    static bool automatic;
    static bool locked;
    static readonly System.Windows.Forms.Timer verify = new System.Windows.Forms.Timer { Interval = 500 };
    static string wanted;
    static int attempts;

    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    static string State()
    {
        uint node, flags, problem;
        if (CM_Locate_DevNodeW(out node, device, 0) != 0 ||
            CM_Get_DevNode_Status(out flags, out problem, node, 0) != 0) return "Disconnected";
        if (problem == 22) return "Off";
        return problem == 0 && (flags & 8) != 0 ? "Online" : "Unavailable";
    }

    static string Detect()
    {
        string found = null;
        using (var query = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_PnPEntity WHERE Present=True"))
        using (var devices = query.Get())
        foreach (ManagementObject item in devices)
        {
            string id = item["PNPDeviceID"] as string;
            if (id == null || !Regex.IsMatch(id, @"\AUSB\\VID_0FD9&PID_(008F)\\[A-Za-z0-9_&.-]+\z")) continue;
            if (found != null) throw new Exception("Connect only one Stream Deck XL during setup.");
            found = id;
        }
        if (found == null) throw new Exception("Connect a Stream Deck XL and try again.");
        return found;
    }

    static dynamic Folder(out dynamic service)
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service.GetFolder("\\");
    }

    // Only Windows' own executable runs as SYSTEM. Neither the action nor its
    // arguments use user-writable configuration or Task Scheduler parameters.
    static void Configure(bool remove)
    {
        dynamic service;
        dynamic root = Folder(out service);
        string id = remove ? null : Detect();
        foreach (string verb in new [] { "enable", "disable", "restart" })
        {
            string name = Prefix + verb;
            if (remove)
            {
                try { root.DeleteTask(name, 0); }
                catch (FileNotFoundException) { }
                continue;
            }
            dynamic task = service.NewTask(0);
            task.RegistrationInfo.Description = "DeckSleep | " + verb + " the paired Stream Deck XL";
            task.Settings.DisallowStartIfOnBatteries = false;
            task.Settings.StopIfGoingOnBatteries = false;
            task.Settings.ExecutionTimeLimit = "PT1M";
            task.Settings.AllowDemandStart = true;
            if (verb == "enable") task.Triggers.Create(8); // boot recovery
            dynamic action = task.Actions.Create(0);
            action.Path = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
            action.Arguments = "/" + verb + "-device \"" + id + "\"";
            string acl = "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;" + Sid + ")";
            root.RegisterTaskDefinition(name, task, 6, "SYSTEM", null, 5, acl);
        }
    }

    static void RunTask(string verb)
    {
        dynamic service;
        dynamic root = Folder(out service);
        root.GetTask(Prefix + verb).Run(null);
    }

    static void Elevated(string argument)
    {
        using (var p = Process.Start(new ProcessStartInfo(Application.ExecutablePath, argument)
            { UseShellExecute = true, Verb = "runas" }))
        {
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception("Administrator setup did not complete.");
        }
    }

    static void StartAtLogin(bool enable)
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Startup))
            if (enable) k.SetValue("DeckSleep", "\"" + App + "\"");
            else k.DeleteValue("DeckSleep", false);
    }

    static void Install()
    {
        device = Detect();
        Directory.CreateDirectory(Home);
        if (!Application.ExecutablePath.Equals(App, StringComparison.OrdinalIgnoreCase))
            File.Copy(Application.ExecutablePath, App, true);
        Elevated("/setup");
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("Device", device);
            k.SetValue("Automatic", 1);
        }
        StartAtLogin(true);
        Process.Start(App, "/tray");
    }

    static void Change(string verb)
    {
        verify.Stop();
        wanted = verb == "disable" ? "Off" : "Online";
        attempts = 0;
        try
        {
            RunTask(verb);
            verify.Start();
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    static void Warn(string detail)
    {
        tray.ShowBalloonTip(5000, "DeckSleep", detail, ToolTipIcon.Warning);
    }

    static Icon Grid(Color color)
    {
        using (var bmp = new Bitmap(32, 32))
        using (var g = Graphics.FromImage(bmp))
        using (var brush = new SolidBrush(color))
        {
            g.FillRectangle(Brushes.MidnightBlue, 0, 3, 32, 26);
            for (int i = 0; i < 12; i++)
                g.FillRectangle(brush, 3 + i % 4 * 7, 6 + i / 4 * 7, 5, 5);
            IntPtr h = bmp.GetHicon();
            try { using (var icon = Icon.FromHandle(h)) return (Icon)icon.Clone(); }
            finally { DestroyIcon(h); }
        }
    }

    static void Session(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            locked = automatic;
            if (locked) Change("disable");
        }
        if (e.Reason == SessionSwitchReason.SessionUnlock && (automatic || locked))
        {
            locked = false;
            Change("enable");
        }
    }

    static void Tray()
    {
        using (var k = Registry.CurrentUser.OpenSubKey(Key))
        {
            device = (string)k.GetValue("Device");
            automatic = (int)k.GetValue("Automatic", 1) != 0;
        }
        using (var menu = new ContextMenuStrip())
        using (var green = Grid(Color.Aquamarine))
        using (var gray = Grid(Color.SlateGray))
        using (tray = new NotifyIcon { ContextMenuStrip = menu })
        {
            var status = menu.Items.Add("");
            status.Enabled = false;
            Action refresh = delegate {
                string s = State();
                tray.Text = status.Text = "Stream Deck XL • " + s;
                tray.Icon = s == "Online" ? green : gray;
            };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Turn off", null, delegate { Change("disable"); });
            menu.Items.Add("Turn on", null, delegate { Change("enable"); });
            menu.Items.Add("Restart", null, delegate { Change("restart"); });
            menu.Items.Add(new ToolStripSeparator());
            var auto = new ToolStripMenuItem("Turn off on lock and restore on unlock") { Checked = automatic, CheckOnClick = true };
            auto.Click += delegate {
                automatic = auto.Checked;
                using (var k = Registry.CurrentUser.CreateSubKey(Key)) k.SetValue("Automatic", automatic ? 1 : 0);
            };
            menu.Items.Add(auto);
            var startup = new ToolStripMenuItem("Start with Windows") { CheckOnClick = true };
            startup.Click += delegate { StartAtLogin(startup.Checked); };
            menu.Items.Add(startup);
            menu.Opening += delegate {
                refresh();
                using (var k = Registry.CurrentUser.OpenSubKey(Startup))
                    startup.Checked = k != null && k.GetValue("DeckSleep") != null;
            };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Application.Exit(); });
            verify.Tick += delegate {
                refresh();
                if (State() == wanted) verify.Stop();
                else if (++attempts >= 16)
                {
                    verify.Stop();
                    Warn("Could not confirm the requested state. Check the XL connection and try again.");
                }
            };
            refresh();
            tray.Visible = true;
            SystemEvents.SessionSwitch += Session;
            if (automatic && State() == "Off") Change("enable");
            Application.Run();
            SystemEvents.SessionSwitch -= Session;
            tray.Visible = false;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            string mode = args.Length == 0 ? "" : args[0];
            if (mode == "/setup" || mode == "/remove") { Configure(mode == "/remove"); return 0; }
            if (mode == "/detect") { device = Detect(); return State() == "Online" ? 0 : 2; }
            if (mode == "/test")
            {
                device = Detect();
                if (State() != "Online") return 3;
                try { RunTask("disable"); WaitFor("Off"); }
                finally { RunTask("enable"); WaitFor("Online"); }
                return 0;
            }
            bool first;
            using (var mutex = new Mutex(true, @"Local\DeckSleep.XL.Tray", out first))
            {
                if (!first) { MessageBox.Show("DeckSleep is running. Exit from its tray menu before reinstalling or removing it."); return 4; }
                if (mode == "/uninstall")
                {
                    RunTask("enable");
                    Thread.Sleep(1000);
                    Elevated("/remove");
                    StartAtLogin(false);
                    Registry.CurrentUser.DeleteSubKeyTree(Key, false);
                    if (!Application.ExecutablePath.Equals(App, StringComparison.OrdinalIgnoreCase)) File.Delete(App);
                }
                else if (mode == "/tray" || (mode == "" && Application.ExecutablePath.Equals(App, StringComparison.OrdinalIgnoreCase))) Tray();
                else { mutex.ReleaseMutex(); mutex.Dispose(); Install(); }
            }
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "DeckSleep", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    static void WaitFor(string target)
    {
        for (int i = 0; i < 40; i++) { Thread.Sleep(250); if (State() == target) return; }
        throw new Exception("Timed out waiting for XL state " + target);
    }
}
