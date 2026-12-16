using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;

using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyVersion("1.1.0.0")]
static partial class DeckSleep
{
    const string Key = @"Software\DeckSleep";
    const string Startup = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeckSleep");
    static readonly string App = Path.Combine(Home, "DeckSleep.exe");
    static readonly string Sid = WindowsIdentity.GetCurrent().User.Value;
    static NotifyIcon tray;
    static bool automatic;
    static bool locked;
    static readonly System.Windows.Forms.Timer verify = new System.Windows.Forms.Timer { Interval = 500 };

    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint node, uint flags);
    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    static Func<string,string> State = ReadState;
    static string ReadState(string device)
    {
        uint node, flags, problem;
        if (CM_Locate_DevNodeW(out node, device, 0) != 0 ||
            CM_Get_DevNode_Status(out flags, out problem, node, 0) != 0) return "Disconnected";
        if (problem == 22) return "Off";
        return problem == 0 && (flags & 8) != 0 ? "Online" : "Unavailable";
    }

    static readonly Dictionary<string,string> Models = new Dictionary<string,string> {
        {"0060","Original"}, {"006D","2019"}, {"0080","MK.2"}, {"00A5","MK.2 Scissor"},
        {"0063","Mini"}, {"0090","Mini MK.2"}, {"00B3","Mini Discord"},
        {"006C","XL"}, {"008F","XL 2022"}, {"0084","+"}, {"00C6","+ XL"},
        {"009A","Neo"}, {"00AA","Studio"}, {"00B8","Module 6"}, {"00B9","Module 15 / MK.2"},
        {"00BA","Module 32"}
    };
    static readonly HashSet<string> paired = new HashSet<string>();
    static readonly HashSet<string> selected = new HashSet<string>();
    static HashSet<string> present = new HashSet<string>();
    static readonly Dictionary<string,string> pending = new Dictionary<string,string>();
    static readonly Dictionary<string,int> ticks = new Dictionary<string,int>();
    static string legacy;
    static Action refresh;
    static string Model(string id)
    {
        var match = Regex.Match(id ?? "", @"\AUSB\\VID_0FD9&PID_([0-9A-F]{4})\\[A-Z0-9_&.-]+\z");
        string name;
        return match.Success && Models.TryGetValue(match.Groups[1].Value, out name) ? name : null;
    }
    static string Label(string id)
    {
        return "Stream Deck " + Model(id) + "  ·  " + id.Substring(id.LastIndexOf('\\')+1).Replace("&","&&");
    }

    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_ID_List_SizeW(out uint n, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
    static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] list, uint n, uint flags);

    static HashSet<string> Detect()
    {
        const uint flags = 0x101; // enumerator + present
        for (int i=0; i<3; i++)
        {
            uint n;
            if (CM_Get_Device_ID_List_SizeW(out n,"USB",flags)!=0) break;
            char[] buf = new char[n];
            if (CM_Get_Device_ID_ListW("USB",buf,n,flags)==0)
                return new HashSet<string>(new string(buf).ToUpperInvariant().Split('\0').Where(id=>Model(id)!=null));
        }
        throw new Exception("Windows could not enumerate USB devices.");
    }

    static string Prefix(string id)
    {
        if (id==legacy) return "DeckSleep XL - ";
        using (var sha = System.Security.Cryptography.SHA256.Create())
            return "DeckSleep " + BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(id)),0,12).Replace("-","") + " - ";
    }

    static void Load()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            legacy = k.GetValue("Device") as string;
            if (Model(legacy)!="XL 2022") legacy=null;
            if (legacy!=null) paired.Add(legacy);
            foreach (var id in (string[])k.GetValue("Paired",new string[0]))
                if (Model(id)!=null) paired.Add(id);
            selected.UnionWith(((string[])k.GetValue("Selected",paired.ToArray())).Where(paired.Contains));
            automatic = (int)k.GetValue("Automatic",1)!=0;
        }
    }
    static void Save()
    {
        using (var k = Registry.CurrentUser.CreateSubKey(Key))
        {
            k.SetValue("Paired",paired.ToArray(),RegistryValueKind.MultiString);
            k.SetValue("Selected",selected.ToArray(),RegistryValueKind.MultiString);
            k.SetValue("Automatic",automatic ? 1 : 0);
        }
    }

    static dynamic Folder(out dynamic service)
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        service.Connect();
        return service.GetFolder("\\");
    }

    // Only Windows' own executable runs as SYSTEM. Neither the action nor its
    // arguments use user-writable configuration or Task Scheduler parameters.
    static void Configure(bool remove, string id)
    {
        dynamic service;
        dynamic root = Folder(out service);
        if (Model(id)==null || (!remove && !Detect().Contains(id))) throw new Exception("Reconnect the selected Stream Deck and retry.");
        foreach (string verb in new [] { "enable", "disable", "restart" })
        {
            string name = Prefix(id) + verb;
            if (remove)
            {
                try { root.DeleteTask(name, 0); }
                catch (FileNotFoundException) { }
                continue;
            }
            dynamic task = service.NewTask(0);
            task.RegistrationInfo.Description = "DeckSleep | " + verb + " the paired Stream Deck";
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

    static Action<string,string> RunTask = StartTask;
    static void StartTask(string id, string verb)
    {
        dynamic service;
        dynamic root = Folder(out service);
        root.GetTask(Prefix(id) + verb).Run(null);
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

    static void Pair(string[] ids)
    {
        if (ids.Length==0) return;
        Elevated("/setup " + String.Join(" ",ids));
        paired.UnionWith(ids);
        selected.UnionWith(ids);
        Save();
    }

    static void Install()
    {
        bool fresh = Registry.GetValue(@"HKEY_CURRENT_USER\Software\DeckSleep","Automatic",null)==null;
        Load();
        Directory.CreateDirectory(Home);
        if (fresh) Pair(Detect().ToArray());
        if (!Application.ExecutablePath.Equals(App, StringComparison.OrdinalIgnoreCase))
            File.Copy(Application.ExecutablePath, App, true);
        Save();
        if (fresh) StartAtLogin(true);
        Process.Start(App, "/tray");
    }

    static void Change(string id, string verb)
    {
        try
        {
            RunTask(id,verb);
            pending[id] = verb=="disable" ? "Off" : "Online";
            ticks[id] = 0;
            verify.Start();
        }
        catch (Exception ex) { Warn(Model(id)+": "+ex.Message); }
    }

    static IEnumerable<string> Targets()
    {
        return selected.Intersect(present);
    }

    static void All(string verb)
    {
        foreach (var id in Targets().ToArray()) Change(id,verb);
    }

    static void Scan()
    {
        try
        {
            Reconcile(Detect());
        }
        catch (Exception ex) { Warn(ex.Message); }
    }

    static void Reconcile(HashSet<string> next)
    {
        var added = next.Except(present).ToArray();
        present = next;
        foreach (var id in added)
        {
            if (!selected.Contains(id) || !automatic || pending.ContainsKey(id)) continue;
            if (locked && State(id)=="Online") Change(id,"disable");
            if (!locked && State(id)=="Off") Change(id,"enable");
        }
        refresh();
    }

    // A hidden top-level window receives DBT_DEVNODES_CHANGED broadcasts.
    sealed class Watch : Form
    {
        readonly System.Windows.Forms.Timer settle = new System.Windows.Forms.Timer { Interval=600 };
        public Watch()
        {
            settle.Tick += delegate { settle.Stop(); Scan(); };
            CreateHandle();
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg==0x219 && m.WParam.ToInt32()==7 && settle!=null)
            {
                settle.Stop();
                settle.Start();
            }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) settle.Dispose();
            base.Dispose(disposing);
        }
    }

    static void Populate(ToolStripMenuItem devices)
    {
        var items = devices.DropDownItems;
        while (items.Count>0) { var old=items[0]; items.RemoveAt(0); old.Dispose(); }
        foreach (var id in present.Union(paired).OrderBy(Label))
        {
            var row = new ToolStripMenuItem(Label(id)+"   ("+State(id)+")");
            row.Checked = selected.Contains(id);
            row.ToolTipText = paired.Contains(id) ? "Include in manual and automatic controls" : "Select to pair with administrator approval";
            row.Click += delegate {
                try
                {
                    if (!paired.Contains(id)) Pair(new[]{id});
                    else
                    {
                        if (!selected.Remove(id)) selected.Add(id);
                        else if (State(id)=="Off" || pending.ContainsKey(id)) Change(id,"enable");
                        Save();
                    }
                    row.Checked = selected.Contains(id);
                    refresh();
                }
                catch (Exception ex) { Warn(ex.Message); }
            };
            items.Add(row);
        }
        if (items.Count==0) items.Add("Connect a USB Stream Deck").Enabled=false;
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
            locked = true;
            if (automatic) All("disable");
        }
        if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            locked = false;
            if (automatic) All("enable");
        }
    }

    static void Tray()
    {
        Load();
        using (var watch = new Watch())
        using (var menu = new ContextMenuStrip())
        using (var green = Grid(Color.Aquamarine))
        using (var gray = Grid(Color.SlateGray))
        using (tray = new NotifyIcon { ContextMenuStrip = menu })
        {
            var status = menu.Items.Add("");
            status.Enabled = false;
            var devices = new ToolStripMenuItem("Devices");
            menu.Items.Add(devices);
            menu.Items.Add(new ToolStripSeparator());
            var off = menu.Items.Add("Turn off",null,delegate { All("disable"); });
            var on = menu.Items.Add("Turn on",null,delegate { All("enable"); });
            var restart = menu.Items.Add("Restart",null,delegate { All("restart"); });
            menu.Items.Add(new ToolStripSeparator());
            refresh = delegate {
                int count = Targets().Count();
                int online = Targets().Count(id=>State(id)=="Online");
                tray.Text = status.Text = "DeckSleep  •  "+online+" online of "+selected.Count+" selected";
                tray.Icon = online>0 ? green : gray;
                off.Enabled = on.Enabled = restart.Enabled = count>0;
                devices.Text = "Devices ("+present.Count+" connected)";
            };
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
                Scan();
                Populate(devices);
                using (var k = Registry.CurrentUser.OpenSubKey(Startup))
                    startup.Checked = k != null && k.GetValue("DeckSleep") != null;
            };
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate { Application.Exit(); });
            verify.Tick += delegate {
                refresh();
                foreach (string id in pending.Keys.ToArray())
                {
                    if (State(id)==pending[id]) pending.Remove(id);
                    else if (++ticks[id]>=16)
                    {
                        pending.Remove(id);
                        Warn(Model(id)+": could not confirm the requested state.");
                    }
                    else if (ticks[id]==5 && State(id)!="Disconnected")
                    {
                        try { RunTask(id,pending[id]=="Off" ? "disable" : "enable"); }
                        catch (Exception ex) { Warn(ex.Message); }
                    }
                }
                if (pending.Count==0) verify.Stop();
            };
            tray.Visible = true;
            SystemEvents.SessionSwitch += Session;
            Scan();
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
            if (mode == "/setup" || mode == "/remove")
            {
                Load();
                foreach (string id in args.Skip(1)) Configure(mode=="/remove",id);
                return 0;
            }
            if (mode == "/detect") return Detect().Count;
            if (mode == "/test")
            {
                Load();
                present=Detect();
                var ids=Targets().ToArray();
                if (ids.Length==0 || ids.Any(id=>State(id)!="Online")) return 3;
                try
                {
                    foreach (var id in ids) RunTask(id,"disable");
                    foreach (var id in ids) WaitFor(id,"Off");
                }
                finally
                {
                    foreach (var id in ids) RunTask(id,"enable");
                    foreach (var id in ids) WaitFor(id,"Online");
                }
                return 0;
            }
            bool first;
            using (var mutex = new Mutex(true, @"Local\DeckSleep.XL.Tray", out first))
            {
                if (!first) { MessageBox.Show("DeckSleep is running. Exit from its tray menu before reinstalling or removing it."); return 4; }
                if (mode == "/uninstall")
                {
                    Load();
                    foreach (var id in paired) if (State(id)=="Off") RunTask(id,"enable");
                    Thread.Sleep(1000);
                    if (paired.Count>0) Elevated("/remove "+String.Join(" ",paired));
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

    static void WaitFor(string id,string target)
    {
        for (int i = 0; i < 40; i++) { Thread.Sleep(250); if (State(id) == target) return; }
        throw new Exception("Timed out waiting for Stream Deck state " + target);
    }
}
