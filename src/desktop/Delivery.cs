using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Delivery
{
    [StructLayout(LayoutKind.Sequential)]
    struct Focus { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public int x,y,r,b; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref Focus info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern int CountClipboardFormats();
    [StructLayout(LayoutKind.Explicit,Size=40)]
    internal struct Input {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public ushort code;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public int flags;
        public Input(ushort key,bool up) { type=1;code=key;scan=0;flags=up?2:0; }
        public Input(char unit,bool up) { type=1;code=0;scan=unit;flags=up?6:4; }
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] keys, int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process,uint rights,out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr buffer,int size,out int length);
    readonly IntPtr window, control, panel;
    readonly uint process,controlThread,windowProcess,windowThread;
    internal bool Typed { get; private set; }

    // Compare mandatory integrity labels. Never elevate or change tokens.
    static string Integrity(uint pid)
    {
        IntPtr processHandle=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if(processHandle==IntPtr.Zero)return null;
        IntPtr token=IntPtr.Zero, buffer=IntPtr.Zero;
        try {
            if(!OpenProcessToken(processHandle,8,out token))return null; // TOKEN_QUERY
            int size;
            GetTokenInformation(token,25,IntPtr.Zero,0,out size); // TokenIntegrityLevel
            if(size<IntPtr.Size || size>1024)return null;
            buffer=Marshal.AllocHGlobal(size);
            if(!GetTokenInformation(token,25,buffer,size,out size))return null;
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
        } finally {
            if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
            if(token!=IntPtr.Zero)CloseHandle(token);
            CloseHandle(processHandle);
        }
    }
    bool SameLevel()
    {
        uint owner;
        if(process==0 || GetWindowThreadProcessId(window,out owner)==0 || owner!=process)return false;
        string level=Integrity(process);
        using(var self=System.Diagnostics.Process.GetCurrentProcess())
            return level!=null && level==Integrity((uint)self.Id);
    }

    // A metadata snapshot at recording start and another before fallback.
    // No event subscription, field contents or names.
    Task<int[]> initial;
    static int sampling;
    Task<int[]> Sample()
    {
        if(Interlocked.CompareExchange(ref sampling,1,0)!=0)return null;
        return Task.Run<int[]>(delegate {
            try {
                if(!Matches() || !IsWindowEnabled(control))return new int[0];
                var cls=new StringBuilder(256);
                if(GetClassName(control,cls,cls.Capacity)==0)return null;
                string name=cls.ToString();
                if(name.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)){
                    int style=GetWindowLongW(control,-16);
                    return style!=0 && (style & 0x820)==0 ? new[]{0} : new int[0]; // password/read-only
                }
                // Shared HWNDs (browser or WPF) need the same editable UIA element.
                var item=AutomationElement.FocusedElement;
                object value;
                if(item==null || item.Current.ProcessId!=process || !item.Current.HasKeyboardFocus)return null;
                if(item.Current.IsPassword || !item.Current.IsEnabled)return new int[0];
                if(item.Current.ControlType!=ControlType.Edit && item.Current.ControlType!=ControlType.Document)
                    return null;
                // RichTextBox and contenteditable often expose only TextPattern.
                // Check the caret's read-only attribute without reading text.
                bool? readOnly=null;
                if(item.TryGetCurrentPattern(ValuePattern.Pattern,out value))
                    readOnly=((ValuePattern)value).Current.IsReadOnly;
                else if(item.TryGetCurrentPattern(TextPattern.Pattern,out value)){
                    var selections=((TextPattern)value).GetSelection();
                    if(selections.Length==1)
                        readOnly=selections[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute) as bool?;
                }
                if(!readOnly.HasValue)return null;
                if(readOnly.Value)return new int[0];
                int[] id=item.GetRuntimeId();
                return id!=null && id.Length>1 && Matches() ? id : null;
            } catch {return null;}
            finally {Interlocked.Exchange(ref sampling,0);}
        });
    }
    internal void StartCheck()
    {
        if(WaitForFocus())initial=Sample();
    }
    internal bool SameHandles(Delivery other)
    {
        return other!=null && window==other.window && control==other.control && process==other.process &&
            controlThread==other.controlThread && windowProcess==other.windowProcess && windowThread==other.windowThread;
    }
    static bool ModifierDown()
    {
        return new[]{0x10,0x11,0x12,0x5b,0x5c,1,2,4,5,6}.Any(k=>GetAsyncKeyState(k)<0);
    }
    static bool MayWaitForRelease()
    {
        // Never wait for a selection, Windows shortcut or unrelated chord.
        return !new[]{0xa0,0xa2,0xa4,0x5b,0x5c,1,2,4,5,6}.Any(k=>GetAsyncKeyState(k)<0) &&
            new[]{0xa1,0xa3,0xa5}.Count(k=>GetAsyncKeyState(k)<0)<=1;
    }
    internal static bool PlainClipboard(string[] formats)
    {
        return formats.All(f=>f=="UnicodeText" || f=="Text" || f=="OEMText" ||
            f=="Locale" || f=="System.String" || f=="DataObject" || f=="Ole Private Data" ||
            f=="ExcludeClipboardContentFromMonitorProcessing");
    }
    internal static bool SameField(int[] before,int[] after)
    {
        return before!=null && after!=null && before.Length>0 && before.SequenceEqual(after);
    }
    internal static bool SafeInline(string text)
    {
        return !String.IsNullOrWhiteSpace(text) && text.Length<=4096 &&
            !text.Any(ch=>Char.IsControl(ch) || ch=='\u2028' || ch=='\u2029');
    }
    bool FieldUnchanged(bool requireKnown)
    {
        // Unknown controls retain the original HWND-based paste. They cannot
        // opt into automatic typing. A known unsafe field always vetoes input.
        if(initial==null || !initial.Wait(80) || initial.Result==null)return !requireKnown;
        if(initial.Result.Length==0)return false;
        var current=Sample();
        return current!=null && current.Wait(180) && SameField(initial.Result,current.Result);
    }

    internal static bool TryTypeOnce(string text,bool allowed,string expected,
                                     Func<bool> ready,Func<uint,Input[],int,uint> send)
    {
        if(!allowed || expected!=null || !SafeInline(text))return false;
        var keys=new Input[text.Length*2];
        for(int i=0;i<text.Length;i++){
            keys[2*i]=new Input(text[i],false);keys[2*i+1]=new Input(text[i],true);
        }
        // Send UTF-16 units exactly once. Never retry even after partial dispatch.
        return ready() && send((uint)keys.Length,keys,40)==keys.Length;
    }

    internal Delivery(Map frame,IntPtr owner)
    {
        panel=owner;
        window = new IntPtr(Convert.ToInt64(frame["hwnd"]));
        control = new IntPtr(Convert.ToInt64(frame["focus"]));
        // Bind to the owners captured by the recording worker. Windows
        // can recycle a handle before the UI processes the result.
        if(frame.ContainsKey("windowOwner")){
            process=Convert.ToUInt32(frame["focusOwner"]);
            controlThread=Convert.ToUInt32(frame["focusThread"]);
            windowProcess=Convert.ToUInt32(frame["windowOwner"]);
            windowThread=Convert.ToUInt32(frame["windowThread"]);
        } else {
            controlThread=GetWindowThreadProcessId(control,out process);
            windowThread=GetWindowThreadProcessId(window,out windowProcess);
        }
    }
    enum FocusState { Invalid, Gap, Ready }
    FocusState Observe()
    {
        Focus f = new Focus {size = Marshal.SizeOf(typeof(Focus))};
        uint pid;
        if(window==IntPtr.Zero || control==IntPtr.Zero || window==panel ||
           process==0 || controlThread==0 || windowProcess==0 || windowThread==0 ||
           GetWindowThreadProcessId(window,out pid)!=windowThread || pid!=windowProcess ||
           GetWindowThreadProcessId(control,out pid)!=controlThread || pid!=process ||
           !GetGUIThreadInfo(0,ref f) || (f.flags & 30)!=0 || window!=f.active ||
           window!=GetForegroundWindow())return FocusState.Invalid;
        if(f.focus==IntPtr.Zero)return FocusState.Gap;
        return control==f.focus ? FocusState.Ready : FocusState.Invalid;
    }
    internal bool Matches() { return Observe()==FocusState.Ready; }
    bool WaitForFocus()
    {
        // Only a transiently null focus in the original window may recover.
        // A different field, active window or owner is a permanent veto.
        for(int attempt=0;;attempt++){
            var state=Observe();
            if(state!=FocusState.Gap || attempt==4)return state==FocusState.Ready;
            Thread.Sleep(12);
        }
    }
    internal static string Inline(string text)
    {
        // Match Python's typing path. Never send control keys to chat.
        return System.Text.RegularExpressions.Regex.Replace(text,@"[\x00-\x1f\x7f-\x9f\u2028\u2029]+"," ").Trim();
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
    static IntPtr clipboardOwner;

    internal static void RestoreClipboard()
    {
        uint current=stamp;
        if (current==0) return;
        try {
            for (int i=0;i<4;i++) {
                uint ignored;
                var change=ClipboardSwap.Write(clipboardOwner,current,previous,null,true,out ignored);
                if(change!=ClipboardSwap.Outcome.Busy)break;
                Thread.Sleep(12);
            }
        } catch { }
        finally {stamp=0;previous=null;}
    }

    // A right-hand hotkey may still be coming up. Never send through a
    // held shortcut, mouse selection, or changed window/control.
    internal static bool Released(Func<bool> matches,Func<bool> held,Action wait)
    {
        for(int i=0;i<5;i++){
            if(!matches())return false;
            if(!held())return true;
            if(i<4)wait();
        }
        return false;
    }
    internal enum Problem { Target, Clipboard, Changed, Locked, Shortcut, Dispatch, Partial, Unsafe }
    internal Problem Failure {get; private set;}
    bool Block(Problem reason)
    {
        Failure=reason;
        return false;
    }
    bool TypeFallback(string text,bool allowed,string expected,uint baseline)
    {
        Failure=Problem.Clipboard;
        Typed=TryTypeOnce(text,allowed,expected,delegate {
            if(!Matches())return Block(Problem.Target);
            if(!SameLevel() || !FieldUnchanged(true))return Block(Problem.Locked);
            if(baseline!=GetClipboardSequenceNumber())return Block(Problem.Changed);
            if(ModifierDown())return Block(Problem.Shortcut);
            if(!Matches())return Block(Problem.Target);
            Failure=Problem.Dispatch;
            return true;
        },delegate(uint n,Input[] keys,int size) {
            uint sent=SendInput(n,keys,size);
            if(sent>0 && sent!=n)Failure=Problem.Partial;
            return sent;
        });
        return Typed;
    }
    internal bool Paste(string text,string expected=null,bool allowTyping=false)
    {
        Typed=false;
        Failure=Problem.Target;
        if (!SafeInline(text))return Block(Problem.Unsafe);
        if (!WaitForFocus())return false;
        try {
            if (!Released(()=>Matches() && MayWaitForRelease(),ModifierDown,()=>Thread.Sleep(12)))
                return Block(Matches()?Problem.Shortcut:Problem.Target);
            RestoreClipboard();
            uint baseline=GetClipboardSequenceNumber();
            Failure=Problem.Clipboard;
            bool keepClipboard;
            try {
                // OLE queries can invoke a delayed renderer, incrementing the
                // sequence or blocking even though we only need the format.
                bool skip=ClipboardSwap.PreserveWithoutReading(allowTyping && expected==null);
                var old=skip?null:Clipboard.GetDataObject();
                // Preserve files, images and rich text without reading their contents.
                keepClipboard=skip || (old!=null && !PlainClipboard(old.GetFormats(false)));
                if(!keepClipboard && CountClipboardFormats()!=0) {
                    if(old==null || !Clipboard.ContainsText())keepClipboard=true;
                    else {
                        previous=Clipboard.GetText();
                        keepClipboard=String.IsNullOrEmpty(previous) || previous.Length>1048576;
                    }
                }
            } catch(ExternalException) {
                keepClipboard=true;
            }
            // Keep sending outside the clipboard exception handler. A failed
            // or partial SendInput must never lead to a second attempt.
            if(keepClipboard)return TypeFallback(text,allowTyping,expected,baseline);
            if (!FieldUnchanged(false))return Block(Problem.Target);
            for(int attempt=0;;attempt++){
                if(!Matches())return Block(Problem.Target);
                if(ModifierDown())return Block(Problem.Shortcut);
                if(baseline!=GetClipboardSequenceNumber())return Block(Problem.Changed);
                uint id;
                var outcome=ClipboardSwap.Write(panel,baseline,text,previous,false,out id);
                if(outcome==ClipboardSwap.Outcome.Ok){clipboardOwner=panel;stamp=id;break;}
                if(outcome==ClipboardSwap.Outcome.Changed)return Block(Problem.Changed);
                if(outcome!=ClipboardSwap.Outcome.Busy)return false;
                if(attempt==3)return TypeFallback(text,allowTyping,expected,baseline);
                Thread.Sleep(12);
            }
            if (stamp!=GetClipboardSequenceNumber()) {RestoreClipboard();return Block(Problem.Changed);}
            Failure=Problem.Target;
            if (!Matches() || (expected!=null && !SelectOwnText(expected))) {RestoreClipboard();return false;}
            if(ModifierDown()) {RestoreClipboard();return Block(Problem.Shortcut);}
            if(!Matches()) {RestoreClipboard();return false;}
            if(stamp!=GetClipboardSequenceNumber()) {RestoreClipboard();return Block(Problem.Changed);}
            var keys=new[]{new Input(17,false),new Input(86,false),new Input(86,true),new Input(17,true)};
            Failure=Problem.Dispatch;
            uint sent=SendInput(4,keys,40);
            if (sent!=4) { RestoreClipboard();return Block(sent==0?Problem.Dispatch:Problem.Partial); }
            uint scheduled=stamp;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
            timer.Tick+=delegate { timer.Stop(); if(stamp==scheduled) RestoreClipboard(); };
            timer.Start();
            return true;
        } catch { RestoreClipboard();return false; }
        finally { if (stamp==0) previous=null; }
    }
}

// The sequence check and write belong inside the same Win32 clipboard
// lock, including restoration. A retrying SetDataObject after a separate
// check can otherwise overwrite a newer user copy.
internal static class ClipboardSwap
{
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr handle);

    [DllImport("user32.dll")] static extern IntPtr GetOpenClipboardWindow();
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    static readonly uint[] Rich={2,8,14,15,17, // bitmap, DIB, EMF, files, DIBV5
        RegisterClipboardFormat("HTML Format"), RegisterClipboardFormat("Rich Text Format"),
        RegisterClipboardFormat("PNG")};
    internal static bool PreserveWithoutReading(bool fallback)
    {
        return (fallback && GetOpenClipboardWindow()!=IntPtr.Zero) ||
            Rich.Any(id=>id!=0 && IsClipboardFormatAvailable(id));
    }
    const uint Unicode=13;
    static readonly uint Private=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");

    // Allocate all handles before clearing. Successful SetClipboardData
    // calls transfer ownership to Windows.
    static IntPtr Allocate(string text)
    {
        IntPtr h=GlobalAlloc(0x42,(UIntPtr)(uint)(text==null?4:checked((text.Length+1)*2)));
        if(h==IntPtr.Zero || text==null)return h;
        var ptr=GlobalLock(h);
        if(ptr==IntPtr.Zero){GlobalFree(h);return IntPtr.Zero;}
        try {Marshal.Copy(text.ToCharArray(),0,ptr,text.Length);}
        finally {GlobalUnlock(h);}
        return h;
    }
    static bool Give(uint format,ref IntPtr data)
    {
        if(SetClipboardData(format,data)==IntPtr.Zero)return false;
        data=IntPtr.Zero;
        return true;
    }
    internal enum Outcome { Ok, Busy, Changed, Failed }
    internal static Outcome Write(IntPtr owner,uint expected,string value,string rollback,bool restoring,out uint stamp)
    {
        stamp=0;
        if(owner==IntPtr.Zero || Private==0)return Outcome.Failed;
        if(!OpenClipboard(owner))return Outcome.Busy;
        IntPtr content=IntPtr.Zero,flag=IntPtr.Zero,backup=IntPtr.Zero;
        try {
            if(expected!=GetClipboardSequenceNumber() || (restoring && GetClipboardOwner()!=owner))
                return Outcome.Changed;
            if(value!=null){
                content=Allocate(value); flag=Allocate(null);
                if(content==IntPtr.Zero || flag==IntPtr.Zero)return Outcome.Failed;
                if(rollback!=null && (backup=Allocate(rollback))==IntPtr.Zero)return Outcome.Failed;
            }
            if(!EmptyClipboard())return Outcome.Failed;
            if(value!=null && (!Give(Private,ref flag) || !Give(Unicode,ref content))){
                if(backup!=IntPtr.Zero)Give(Unicode,ref backup);
                return Outcome.Failed;
            }
        } finally {
            CloseClipboard();
            if(content!=IntPtr.Zero)GlobalFree(content);
            if(flag!=IntPtr.Zero)GlobalFree(flag);
            if(backup!=IntPtr.Zero)GlobalFree(backup);
        }
        stamp=GetClipboardSequenceNumber();
        return GetClipboardOwner()==owner && stamp!=0 ? Outcome.Ok : Outcome.Changed;
    }
}
