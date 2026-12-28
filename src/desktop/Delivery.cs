using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed class Delivery
{
    [StructLayout(LayoutKind.Sequential)]
    struct Focus { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public int x,y,r,b; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref Focus info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Input {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public ushort code;
        [FieldOffset(12)] public int flags;
        public Input(ushort key,bool up) { type=1;code=key;flags=up?2:0; }
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] keys, int size);
    readonly IntPtr window, control;
    internal Delivery(Map frame)
    {
        window = new IntPtr(Convert.ToInt64(frame["hwnd"]));
        control = new IntPtr(Convert.ToInt64(frame["focus"]));
    }
    internal bool Matches()
    {
        Focus f = new Focus {size = Marshal.SizeOf(typeof(Focus))};
        return window != IntPtr.Zero && control != IntPtr.Zero && GetGUIThreadInfo(0,ref f)
            && (f.flags & 30)==0 && window==f.active && window==GetForegroundWindow() && control==f.focus;
    }
    internal static string Inline(string text)
    {
        return String.Join(" ", text.Split(new[]{'\r','\n','\u2028','\u2029'}).Select(t=>t.Trim()).Where(t=>t.Length>0));
    }

    // Read only the bounded range immediately before the caret on explicit
    // restore. Do not simulate backspaces or Ctrl+Z in an unrelated editor.
    bool SelectOwnText(string expected)
    {
        try {
            if (!Matches() || String.IsNullOrEmpty(expected)) return false;
            AutomationElement item = AutomationElement.FocusedElement;
            object value;
            if (item == null || item.Current.IsPassword || !item.Current.HasKeyboardFocus ||
                !item.TryGetCurrentPattern(TextPattern.Pattern, out value)) return false;
            var ranges = ((TextPattern)value).GetSelection();
            if (ranges.Length!=1 || ranges[0].GetText(1).Length!=0) return false;
            var r = ranges[0].Clone();
            r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start,TextUnit.Character,-expected.Length);
            if (r.GetText(expected.Length+1)!=expected || !Matches() ||
                !item.Equals(AutomationElement.FocusedElement)) return false;
            var current = ((TextPattern)value).GetSelection();
            if (current.Length!=1 || !current[0].Compare(ranges[0])) return false;
            r.Select();
            var selected=((TextPattern)value).GetSelection();
            return Matches() && item.Equals(AutomationElement.FocusedElement) &&
                selected.Length==1 && selected[0].Compare(r) && selected[0].GetText(expected.Length+1)==expected;
        } catch { return false; }
    }

    static uint stamp;
    static string previous;
    static bool hadText;
    internal static void RestoreClipboard()
    {
        if (stamp==0) return;
        try {
            if (GetClipboardSequenceNumber()==stamp) {
                if (hadText) SetPrivateText(previous);
                else Clipboard.Clear();
            }
        } catch { }
        stamp=0;
        previous=null;
    }
    static void SetPrivateText(string text)
    {
        var data=new DataObject();
        data.SetText(text);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing",new System.IO.MemoryStream(new byte[4]));
        Clipboard.SetDataObject(data,true);
    }
    internal bool Paste(string text,string expected=null)
    {
        if (!Matches() || String.IsNullOrWhiteSpace(text) || text.Length>4096 ||
            text.Any(Char.IsControl)) return false;
        try {
            if (new[]{0x10,0x11,0x12,0x5b,0x5c}.Any(k=>GetAsyncKeyState(k)<0)) return false;
            RestoreClipboard();
            uint baseline=GetClipboardSequenceNumber();
            var old=Clipboard.GetDataObject();
            // Do not destroy complex clipboard formats or read files/images.
            if (old!=null && old.GetFormats(false).Any(f=> f!="UnicodeText" && f!="Text" &&
                f!="OEMText" && f!="Locale" && f!="System.String" && f!="DataObject" &&
                f!="Ole Private Data" && f!="ExcludeClipboardContentFromMonitorProcessing")) return false;
            hadText=Clipboard.ContainsText();
            previous=hadText ? Clipboard.GetText() : null;
            if (baseline!=GetClipboardSequenceNumber() || !Matches()) return false;
            SetPrivateText(text);
            stamp=GetClipboardSequenceNumber();
            if (!Matches() || Clipboard.GetText()!=text || stamp!=GetClipboardSequenceNumber()) {
                RestoreClipboard(); return false;
            }
            if (expected!=null && !SelectOwnText(expected)) {RestoreClipboard();return false;}
            if(!Matches() || stamp!=GetClipboardSequenceNumber()) {RestoreClipboard();return false;}
            var keys=new[]{new Input(17,false),new Input(86,false),new Input(86,true),new Input(17,true)};
            if (SendInput(4,keys,40)!=4) { RestoreClipboard();return false; }
            uint id=stamp;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
            timer.Tick+=delegate { timer.Stop(); if(stamp==id) RestoreClipboard(); };
            timer.Start();
            return true;
        } catch { RestoreClipboard();return false; }
        finally { if (stamp==0) previous=null; }
    }
}
