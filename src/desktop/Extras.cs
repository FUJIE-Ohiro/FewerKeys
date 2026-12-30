using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Map = System.Collections.Generic.Dictionary<string,object>;
using Forms = System.Windows.Forms;

internal sealed partial class Panel
{
    static string P(string zh,string en,string ja) { return L.P(zh,en,ja); }
    Journal journal;
    Forms.NotifyIcon tray;
    Window bubble;
    readonly DispatcherTimer fade=new DispatcherTimer(), expiry=new DispatcherTimer();
    Map lastState, welcomeData;
    bool settingsOpen, welcoming, listening, historyOpen, choosing, replaceRetry;
    string setupMessage;
    bool setupError;
    int setupPercent;
    Delivery target;
    Entry current, editing;
    string ticket;
    string padSnapshot;
    int padEnd;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int key);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd,int key,int value);

    void BindExtras()
    {
        window.IsVisibleChanged+=delegate { if(!window.IsVisible)CancelNoiseCheck(); };
        window.StateChanged+=delegate { if(window.WindowState==WindowState.Minimized)CancelNoiseCheck(); };
        Button("LearningState").Click+=delegate{
            if(!LearningActive)LearningPage();else LearningReport();
        };
        Button("Preferences").Click+=delegate { SettingsPage(); };
        Button("Journal").Click+=delegate { History(); };
        Button("Redo").Click+=delegate { Rewrite(current); };
        Button("Maximize").Click+=delegate { ToggleMax(); };
        var locale=Get<ComboBox>("Locale");
        locale.ItemsSource=new[]{"简体中文","English","日本語"};
        locale.SelectedIndex=0;
        L.Bind(window);
        locale.SelectionChanged+=delegate {
            if(choosing || locale.SelectedIndex<0)return;
            ChangeLanguage(new[]{"zh","en","ja"}[locale.SelectedIndex]);
        };
        fade.Tick+=delegate { HideBubble(); };
        expiry.Interval=TimeSpan.FromSeconds(30);
        expiry.Tick+=delegate { Expire(); };
    }
    void BeginExtras()
    {
        string dataDir=System.IO.Path.Combine(Environment.GetEnvironmentVariable("LOCALVOICE_HOME") ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LocalVoice"),"data");
        journal=new Journal(dataDir);
        ReadPrompt(dataDir);
        learning=new Learning(System.IO.Path.Combine(dataDir,"personal-v1"));
        window.Activated+=delegate{PersonalNotice();};
        Button("Preferences").Visibility=Button("Journal").Visibility=Button("ExitApp").Visibility=Visibility.Collapsed;
        ChangeLanguage(journal.Language);
        Get<ScrollViewer>("MainBody").Visibility=Get<Border>("Footer").Visibility=Visibility.Collapsed;
        window.SourceInitialized+=delegate {
            tray=new Forms.NotifyIcon { Icon=System.Drawing.Icon.ExtractAssociatedIcon(
                System.Reflection.Assembly.GetExecutingAssembly().Location),Text=BrandName,Visible=true };
            string icon=System.IO.Path.Combine(System.IO.Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location),"FewerKeys.ico");
            if(File.Exists(icon)) tray.Icon=new System.Drawing.Icon(icon);
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e) {
                if(e.Button==Forms.MouseButtons.Left) Open();
            };
            TrayMenu();
            expiry.Start();
        };
        Application.Current.SessionEnding+=delegate { ExitNow(); };
    }
    static string BrandName { get { return L.T("FewerKeys · 随口写"); } }
    void ChangeLanguage(string id)
    {
        HideBubble();
        choosing=true;
        Get<ComboBox>("Locale").SelectedIndex=id=="en"?1:id=="ja"?2:0;
        choosing=false;
        if(journal!=null && (journal.Language!=id || welcoming) && !journal.Failed){journal.Language=id;journal.Preferences();}
        L.Language=id; L.Refresh();DrawRail(); RefreshLearningStatus();
        if(lastState!=null) VoiceStatus("",false);
        feedback.Stop();
        window.Title=BrandName;
        if(tray!=null) TrayMenu();
        var importRow=Get<WrapPanel>("ImportRow");
        importRow.Children.Clear();
        ImportButton(importRow);
        if(welcoming) { Plans(welcomeData);return; }
        if(transfer!=null)transfer.Refresh();
        if(setup) { if(transfer==null)Progress(setupMessage,setupPercent,setupError);return; }
        if(lastState!=null) {
            bool api=Get<StackPanel>("ApiPanel").Visibility==Visibility.Visible;
            Update(lastState); if(api) Tab(true);
            if(lastText!=null) ShowResult(lastText,hasSuggestion?null:otherText,hasSuggestion?otherText:null,false,needsPreview);
            if(section=="Personal")LearningPage();else if(settingsOpen) SettingsPage(); else if(historyOpen) History();
        }
    }
    void TrayMenu()
    {
        tray.Text=BrandName;
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add(P("打开随口写","Open FewerKeys","こえうちを開く"),null,delegate{Open();});
        menu.Items.Add(P("历史记录","History","履歴"),null,delegate{Open(); History();});
        menu.Items.Add(P("设置","Settings","設定"),null,delegate{Open(); SettingsPage();});
        menu.Items.Add(P("退出","Quit","終了"),null,delegate{ExitNow();});
        var previous=tray.ContextMenuStrip;
        tray.ContextMenuStrip=menu;
        if(previous!=null) previous.Dispose();
    }
    void Open() { window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate(); }
    void ToggleMax() {window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    void ExitNow() {RemoveNoiseCheck();Send(new {op="quit"});Quit();}
    void ShutdownExtras()
    {
        RemoveNoiseCheck();
        StopLearningWatch();
        if(tray!=null) { tray.Visible=false;tray.Dispose();tray=null; }
        StopHint(); expiry.Stop(); HideBubble(); Delivery.RestoreClipboard();
    }
    void ForgetCurrent()
    {
        StopLearningWatch();
        ClearResult(); current=null;target=null;padSnapshot=null;HideBubble();
    }
    void Expire()
    {
        var now=DateTime.UtcNow;
        bool changed=journal.Prune(now);
        if(changed) journal.Save();
        if(current!=null && journal.Expired(current,now)) ForgetCurrent();
        if(editing!=null && journal.Expired(editing,now)) {editing=null;ticket=null;}
        if(changed && historyOpen) History();
    }
    void Remember(string result,string source,bool pad,bool failed)
    {
        padSnapshot=null;
        if(pad) {
            var field=Get<TextBox>("Pad");
            padEnd=field.SelectionStart;
            padSnapshot=result.Replace("\r\n","\n").Replace("\n","\r\n");
            if(!field.Text.Substring(0,padEnd).EndsWith(padSnapshot,StringComparison.Ordinal))padSnapshot=result;
        }
        current=new Entry{Raw=source??result,Text=result,At=DateTime.UtcNow.Ticks,Pending=failed};
        journal.Add(current);
        if(historyOpen) History();
    }
    bool ReplaceCurrent(string value)
    {
        var item=current;
        if(item==null || item.Pending || listening || setup || welcoming || editing!=null)return false;
        var field=Get<TextBox>("Pad");
        if(padSnapshot!=null && window.IsActive && field.IsKeyboardFocused && field.SelectionStart==padEnd &&
           field.SelectionLength==0 && padEnd<=field.Text.Length &&
           field.Text.Substring(0,padEnd).EndsWith(padSnapshot,StringComparison.Ordinal)) {
            feedback.Stop();
            field.Select(padEnd-padSnapshot.Length,padSnapshot.Length);
            InsertInPad(field,value,item.Raw);
            return true;
        }
        return target!=null && target.Paste(Delivery.Inline(value),Delivery.Inline(item.Text));
    }
    bool Restore()
    {
        if(current==null || current.Raw==current.Text)return false;
        if(learnedHit && countedEntry==current && LearningActive)
            learning.Track(AllowedHere()?learningApp:null,takeDay,"dismissedHit");
        StopLearningWatch();
        CountLocal("undo");
        bool ok=ReplaceCurrent(current.Raw);
        if(ok) {
            target=null;padSnapshot=null;
            VoiceStatus(P("已请求恢复原文，请核对","Check the restored text","原文を確認してください"),false);
        } else {
            VoiceStatus(P("位置无法核对，请复制原文","Copy the original manually","原文をコピーしてください"),true);
        }
        return ok;
    }
    void Rewrite(Entry item,bool inPlace=false)
    {
        if(item==null || editing!=null || listening || setup || welcoming || lastState==null)return;
        if(size=="raw") {
            Open();ShowModels();
            Get<Expander>("ModelLibrary").IsExpanded=true;
            Get<Expander>("ModelLibrary").BringIntoView();
            VoiceStatus(P("请先选择文字模型或启用 API","Choose an editor or enable API first.","先にモデルか API を選択してください"),true);
            return;
        }
        if(size=="api" && !Ask(P("仅将这条原文发送到 ","Send only this transcript to ","この原文だけを送信しますか？ ")+lastState["host"]+" ?"))return;
        StopLearningWatch();
        CountLocal("retry");
        replaceRetry=inPlace && item==current && !item.Pending;
        editing=item;ticket=Guid.NewGuid().ToString("N");
        Send(new {op="rewrite",source=item.Raw,ticket=ticket,grant=lastState["grant"]});
        HideBubble();
        ActivityWave("editing");indicator.Show(window,"editing");
    }
    void Rewritten(Map data)
    {
        StopHint(); ActivityWave("idle");indicator.Show(window,"idle");
        if(editing==null || (string)data["ticket"]!=ticket)return;
        var item=editing;editing=null;ticket=null;
        string reason=(string)data["reason"];
        if(reason!="ok" && reason!="review") {
            VoiceStatus(reason=="memory"?L.T("显存紧张，本次仅转写"):
                P("重新整理失败，保留上一版","Rewrite failed. Previous text kept.","再整理失敗。元の結果を保持しました"),true);
            if(current!=null)Bubble(true);else indicator.Show(window,"error");
            return;
        }
        string value=(string)data["text"];
        // A history action never edits the foreground app. For a toolbar retry,
        // check the original insertion again after model inference completes.
        bool here=replaceRetry && item==current && reason=="ok" && !listening;
        bool applied=here && ReplaceCurrent(value);
        bool pad=applied && padSnapshot!=null;
        if(!applied)target=null;
        Remember(value,item.Raw,pad,!applied);
        ShowResult(value,item.Raw,null,!applied,false);
        string note=applied ? P("已重新整理，请核对","Check the rewrite","再整理結果をご確認ください") :
            P("重新整理完成 · 未自动输入","Rewritten · not inserted","再整理済み · 未入力");
        VoiceStatus(note,false);Bubble();
    }
}
