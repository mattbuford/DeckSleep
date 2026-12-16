using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Win32;

static partial class DeckSleep
{
    static void Check(bool ok,string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS "+name);
    }
    public static void TestSuite()
    {
        const string usb=@"USB\VID_0FD9&PID_";
        string a=usb+@"008F\ONE", b=usb+@"008F\TWO", c=usb+@"009A\THREE";
        Check("0060 006D 0080 00A5 0063 0090 00B3 006C 008F 0084 00C6 009A 00AA 00B8 00B9 00BA".Split(' ').All(pid=>Model(usb+pid+@"\S")!=null),"16 product IDs");
        Check(new[]{usb+@"0086\P",usb+@"FFFF\Q",a.Replace("USB","HID"),a.Replace("0FD9","0000"),a+"\"",usb+@"008F&MI_00\ONE"}.All(id=>Model(id)==null),"exclude pedal, unknown, interface and malformed paths");
        Check(Prefix(a)!=Prefix(b),"distinct tasks for identical models");
        legacy=a;
        Check(Prefix(a)=="DeckSleep XL - ","reuse v1 pairing");
        refresh=delegate {};
        State=id=>"Online";
        var calls=new List<string>();
        RunTask=(id,verb)=>calls.Add(verb+id);
        paired.UnionWith(new[]{a,b});
        selected.UnionWith(paired);
        automatic=true;
        Reconcile(new HashSet<string>{a,b,c});
        using (var menu=new ToolStripMenuItem())
        {
            Populate(menu);
            Populate(menu);
            Check(menu.DropDownItems.Count==3 && menu.DropDownItems.Cast<ToolStripMenuItem>().Count(i=>i.Checked)==2,"checkbox menu and unpaired device");
        }
        Session(null,new SessionSwitchEventArgs(SessionSwitchReason.SessionLock));
        Check(calls.Count==2 && calls.Contains("disable"+a) && calls.Contains("disable"+b),"lock selected only");
        calls.Clear();
        pending.Clear();
        Reconcile(new HashSet<string>{b,c});
        Reconcile(new HashSet<string>{a,b,c});
        Check(calls.SequenceEqual(new[]{"disable"+a}),"reconnect during lock");
        calls.Clear();
        Session(null,new SessionSwitchEventArgs(SessionSwitchReason.SessionUnlock));
        Check(calls.Count==2 && calls.Contains("enable"+a) && calls.Contains("enable"+b),"unlock both");
        calls.Clear();
        selected.Remove(a);
        All("restart");
        Check(calls.SequenceEqual(new[]{"restart"+b}),"manual selection");
        automatic=false;
        calls.Clear();
        Session(null,new SessionSwitchEventArgs(SessionSwitchReason.SessionLock));
        Session(null,new SessionSwitchEventArgs(SessionSwitchReason.SessionUnlock));
        Check(calls.Count==0,"automatic switching disabled");
        verify.Stop();
    }
}

class Tests
{
    [STAThread] static void Main() { DeckSleep.TestSuite(); }
}
