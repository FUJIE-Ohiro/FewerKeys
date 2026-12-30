using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Map = System.Collections.Generic.Dictionary<string, object>;

// Thin Windows view. Python owns the engines, validation and preferences.
internal sealed partial class Panel
{
    readonly Window window;
    readonly StreamWriter output;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly VoiceIndicator indicator = new VoiceIndicator();
    readonly PadFeedback feedback;
    bool exiting, setup, padTarget;
    Delivery recordingTarget;
    string lastText, otherText;
    bool hasSuggestion, needsPreview, expanded;
    Map downloads = new Map();
    string size = "", speechSize = "", fallback = "raw";

    T Get<T>(string name) where T : class { return (T)window.FindName(name); }
    Button Button(string name) { return Get<Button>(name); }
    TextBlock Label(string name) { return Get<TextBlock>(name); }
    static Brush Brush(string color) { return (Brush)new BrushConverter().ConvertFromString(color); }
    static Visibility Visible(bool value) { return value ? Visibility.Visible : Visibility.Collapsed; }

    Panel(Window view)
    {
        window = view;
        feedback = new PadFeedback(view);
        output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        BindStudio();
        Get<Grid>("Caption").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
            if (e.ClickCount==2) ToggleMax();
            else if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        Button("CloseWindow").Click += delegate { window.Close(); };
        Button("ExitApp").Click += delegate { ExitNow(); };
        Button("Minimize").Click += delegate { window.WindowState = WindowState.Minimized; };
        window.Closing += delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            if (!exiting && tray!=null && !setup && !welcoming) { e.Cancel=true; window.Hide(); return; }
            ShutdownExtras();
            if (!exiting)
            {
                exiting = true;
                Send(new { op = "quit" });
            }
            indicator.Close();
            ClearResult();
            Get<PasswordBox>("Secret").Clear();
        };
        Button("CopyLast").Click += delegate { CopyText(lastText, hasSuggestion ? L.T("原文") : L.T("结果")); };
        Button("CopyOther").Click += delegate { CopyText(otherText, hasSuggestion ? L.T("建议") : L.T("原文")); };
        Button("ToggleReview").Click += delegate { ShowComparison(!expanded); };
        Button("ClearLast").Click += delegate {
            feedback.Stop();
            ForgetCurrent();
            VoiceStatus(L.T("已清除暂存的听写结果。"), false);
        };
        var pad = Get<TextBox>("Pad");
        // WPF fields in a window share a native HWND. Never route speech to
        // whichever field happens to be active when recognition finishes.
        window.Deactivated += delegate { padTarget = false; };
        pad.LostKeyboardFocus += delegate { padTarget = false; };
        pad.SelectionChanged += delegate { padTarget = false; };
        pad.TextChanged += delegate {
            padTarget = false;
            Label("Hint").Visibility = Visible(pad.Text.Length == 0);
        };
        var url = Get<TextBox>("Endpoint");
        url.TextChanged += delegate { Label("UrlHint").Visibility = Visible(url.Text.Length == 0); };
        Button("Refresh").Click += delegate { Busy(L.T("正在检测硬件…")); Send(new { op = "refresh" }); };
        RevealChoices(Get<Expander>("ModelLibrary"));
        Button("LocalTab").Click += delegate {
            var option=Combination(lastState,speechSize,fallback);
            if(size=="api" && option!=null && !(bool)option["allowed"])fallback="raw";
            if(size=="api" && option!=null && !Ask(P("停用本次 API，改用以下本地组合吗？",
                "Disconnect the current API and switch to this local setup?",
                "現在の API を無効にして、次の構成に切り替えますか？")+"\n\n"+PairName(speechSize,fallback)))return;
            Get<PasswordBox>("Secret").Clear();
            Tab(false);
            if (size == "api") Local(fallback);
        };
        Button("ApiTab").Click += delegate { Tab(true); };
        Button("SpeechSense").Click += delegate { Choose("SpeechSense", "sense", "SenseVoice Small", true); };
        Button("Speech06").Click += delegate { Choose("Speech06", "0.6b", "Qwen3-ASR 0.6B", true); };
        Button("Speech17").Click += delegate { Choose("Speech17", "1.7b", "Qwen3-ASR 1.7B", true); };
        Button("Four").Click += delegate { Choose("Four", "4b", "Qwen3 4B Instruct 2507"); };
        Button("Seven").Click += delegate { Choose("Seven", "7b", "Qwen2.5 7B"); };
        Button("Fourteen").Click += delegate { Choose("Fourteen", "14b", "Qwen3 14B"); };
        Button("RetrySetup").Click += delegate {
            Progress(L.T("正在重试…"), -1, false);
            Send(new { op = "retry" });
        };
        Button("CancelSetup").Click += delegate { window.Close(); };
        Button("Raw").Click += delegate { Local("raw"); };
        Button("Apply").Click += delegate {
            Busy(L.T("正在检查配置…"));
            var secret = Get<PasswordBox>("Secret");
            Send(new { op = "prepare", @base = url.Text.Trim(), model = Get<TextBox>("Model").Text.Trim(),
                       key = secret.Password });
            secret.Clear();
        };
        Tab(false);
        BindExtras();
    }

    void Choose(string name, string target, string title, bool speech = false)
    {
        string amount = Button(name).Tag as string;
        if (amount == null)
        {
            if (!speech) Local(target);
            else if (target != speechSize)
            {
                Busy(L.T("正在切换语音识别模型…"));
                Send(new { op = "speech", size = target });
            }
            return;
        }
        if(amount=="0 MB") {
            Get<StackPanel>("Controls").IsEnabled=false;
            Send(new { op = speech ? "downloadSpeech" : "download", size = target });
            return;
        }
        string prompt = L.T("下载 ") + title + L.T(" 到这台电脑？\n\n预计下载 ") + L.T(amount)
                      + L.T("。请确认网络和磁盘空间充足。下载后会自动切换到此")
                      + (speech ? L.T("语音识别") : L.T("文字整理")) + L.T("模型。");
        if(speech && size=="api")prompt+=P("\n本次 API 设置保持不变。","\nYour current API stays connected.","\n現在の API は引き続き有効です。");
        if (!Ask(prompt)) return;
        Get<StackPanel>("Controls").IsEnabled=false;
        Send(new { op = speech ? "downloadSpeech" : "download", size = target });
    }

    void SetSetup(bool active)
    {
        if (active) feedback.Stop();
        ShowShell(!active);
        setup = active;
        Button("Preferences").Visibility=Button("Journal").Visibility = Visible(!active);
        Get<ComboBox>("Locale").Visibility=Visible(active);
        if(active) HideBubble();
        Get<ScrollViewer>("SetupOverlay").Visibility = Visible(active);
        Button("ExitApp").Visibility = Get<Border>("Footer").Visibility =
            Get<ScrollViewer>("MainBody").Visibility = Visible(!active);
        Button("CloseWindow").ToolTip = active ? L.T("取消并退出") : L.T("隐藏到托盘");
    }

    void Progress(string message, int percent, bool error)
    {
        Get<StackPanel>("SetupLegacy").Visibility=Visibility.Visible;
        Get<StackPanel>("SetupTransfers").Visibility=Visibility.Collapsed;
        if (!setup) SetSetup(true);
        Label("SetupTitle").Text = error ? L.T("准备未完成") : (size.Length == 0 ? L.T("准备本地听写") : L.T("准备本地模型"));
        setupMessage=message; setupPercent=percent; setupError=error;
        Label("SetupText").Text = L.T(message);
        Label("SetupIcon").Text = error ? "\uE7BA" : "\uE896";
        Label("SetupIcon").Foreground = Brush(error ? "#A44A24" : "#116E50");
        Get<Border>("SetupMark").Background = Brush(error ? "#FFF2E8" : "#E2F5ED");
        var progress = Get<ProgressBar>("SetupProgress");
        progress.IsIndeterminate = !error && percent < 0;
        progress.Value = Math.Max(0, Math.Min(100, percent));
        Get<DockPanel>("SetupTrack").Visibility = Visible(!error);
        Label("SetupPercent").Visibility = Visible(percent >= 0);
        Label("SetupPercent").Text = progress.Value + "%";
        Label("SetupHint").Text = error ? L.T("请根据提示检查网络连接或可用磁盘空间，然后重试。") :
            L.T("可以最小化窗口等待。完成后会自动返回听写界面。");
        Button("RetrySetup").Visibility = Visible(error);
        Button("CancelSetup").Content = error ? L.T("退出") : L.T("取消并退出");
        if (error) Button("RetrySetup").Focus();
    }

    void Local(string target)
    {
        if (size == target) return;
        Busy(L.T("正在切换本地模型…"));
        Send(new { op = "local", size = target });
    }

    void Busy(string text)
    {
        Label("Status").Text = L.T(text);
        Label("RunMode").Text=P("准备中","Preparing","準備中");
        Button("PadRecord").IsEnabled=false;
        Get<StackPanel>("Controls").IsEnabled = false;
        Get<Ellipse>("StatusDot").Fill = Brush("#AA7925");
    }

    void Tab(bool api)
    {
        if(api)Get<Expander>("ModelLibrary").IsExpanded=true;
        Get<StackPanel>("LocalPanel").Visibility = Visible(!api);
        Get<StackPanel>("ApiPanel").Visibility = Visible(api);
        Button("LocalTab").Background = api ? Brushes.Transparent : Brushes.White;
        Button("ApiTab").Background = api ? Brushes.White : Brushes.Transparent;
        Button("LocalTab").FontWeight = api ? FontWeights.Normal : FontWeights.Bold;
        Button("ApiTab").FontWeight = api ? FontWeights.Bold : FontWeights.Normal;
        Label("Note").Visibility = Visibility.Collapsed;
    }

    void SpeechTile(string name, string tag, Map speech)
    {
        var button = Button(name);
        bool installed = Object.Equals(((Map)speech["installed"])[tag], true);
        bool selected = installed && tag == speechSize;
        var offers = (Map)speech["downloads"];
        int mib = !installed && offers.ContainsKey(tag) ? Convert.ToInt32(offers[tag]) : 0;
        var choice=Combination(lastState,tag,size);
        var speechOnly=Combination(lastState,tag,"raw");
        int mb=speechOnly!=null?Convert.ToInt32(speechOnly["mb"]):(int)Math.Round(mib*1.048576);
        string amount=PlanAmount(mb);
        button.Tag = !installed && offers.ContainsKey(tag) ? amount : null;
        button.IsEnabled = choice!=null?(bool)choice["allowed"]:installed || mb > 0;
        var body=new StackPanel();
        var title=Line(body,VoiceName(tag),14);
        title.FontWeight=FontWeights.SemiBold;
        title.Margin=new Thickness(0,0,0,3);
        string status=selected ? P("✓  正在使用","✓  In use","✓  使用中"):
            !button.IsEnabled ? (choice!=null ? PlanBlock(choice):L.T("未安装")):
            mb>0? P("下载 ","Download ","取得 ")+amount : installed?P("已安装","Installed","取得済み"):P("可从缓存安装","Use cache","キャッシュから導入");
        var hint=Line(body,status,13);
        hint.Margin=new Thickness(0);
        hint.Foreground=Brush(!button.IsEnabled?"#97451F":selected?"#07654F":"#586964");
        title.HorizontalAlignment=hint.HorizontalAlignment=HorizontalAlignment.Center;
        button.Content=body;
        System.Windows.Automation.AutomationProperties.SetName(button,VoiceName(tag)+" "+status);
        button.Background = selected ? Brush("#F0FAF5") : Brushes.White;
        button.BorderBrush = Brush(selected ? "#228263" : "#DBE0DE");
        button.ToolTip = !button.IsEnabled?status+"   ·   "+PairName(tag,size):
            selected ? L.T("当前使用的本地识别模型") : mb==0 ? L.T("仅切换语音识别，保留文字整理设置") :
            L.T("确认下载并切换语音识别模型");
    }

    void Tile(string name, string tag, string detail, string recommended, bool installed)
    {
        bool selected = tag == size;
        bool suggest = tag == recommended;
        var button = Button(name);
        button.Background = selected ? Brush("#F0FAF5") : Brushes.White;
        button.BorderBrush = Brush(selected ? "#228263" : "#DBE0DE");
        Label(name + "Check").Visibility = Visible(selected);
        string amount = !installed && downloads.ContainsKey(tag) ? downloads[tag] as string : null;
        bool available = !String.IsNullOrWhiteSpace(amount);
        button.Tag = available ? amount : null;
        Label(name + "Detail").Text = installed ? (suggest ? L.T("推荐  ·  ") : "") + detail :
            available ? (suggest ? L.T("推荐下载 · ") : L.T("下载 · ")) + amount.Replace("约 ", "") : L.T("未安装");
        Label(name + "Detail").Foreground = Brush(suggest || available ? "#047357" : "#606C68");
        button.IsEnabled = installed || available;
        button.ToolTip = installed ? L.T("使用此模式") : available ? L.T("确认下载 ") + L.T(amount) :
            L.T("请按照安装说明配置 GGUF 和 llama.cpp，再点重新检测");
    }

    static string Memory(object number)
    {
        return number == null ? L.T("未知") : Convert.ToDouble(number).ToString("0.#") + " GB";
    }

    void Update(Map state)
    {
        lastState=state;
        ShowShell(true);
        Get<ComboBox>("Locale").Visibility=Visibility.Collapsed;
        Label("CurrentPair").Visibility=Visibility.Collapsed;
        if (setup)
        {
            if(transfer!=null && transfer.Initial)EndTransfer();
            SetSetup(false);
            Get<ScrollViewer>("MainBody").ScrollToTop();
            if(section=="Home")Get<TextBox>("Pad").Focus();
        }
        downloads = state.ContainsKey("downloads") ? (state["downloads"] as Map ?? new Map()) : new Map();
        string previous = size;
        size = (string)state["size"];
        fallback = (string)state["defaultLocal"];
        bool api = size == "api";
        bool raw = size == "raw";
        bool busy = (bool)state["busy"];
        var hw = (Map)state["hardware"];
        var advice = (Map)state["advice"];
        var installed = (Map)state["installed"];
        string selected = (string)advice["selected"];
        string suitable = advice.ContainsKey("suitable") ? (string)advice["suitable"] : null;
        if (selected == "raw" && suitable != null && downloads.ContainsKey(suitable)
            && installed.ContainsKey(suitable) && !(bool)installed[suitable])
            selected = suitable;
        string gpu = hw["gpu"].ToString().Replace("NVIDIA GeForce ", "").Replace(" Laptop GPU", " Laptop");
        Label("Hardware").Text = L.T(gpu) + (hw["vram_gib"] == null ? "" : "  ·  " + Memory(hw["vram_gib"]) + L.T(" 显存"))
                                 + "  ·  " + Memory(hw["ram_gib"]) + L.T(" 内存");
        Label("Hardware").ToolTip = L.T((string)hw["cpu"]) + "\n" + L.T((string)hw["gpu"]) + L.T("\n检测时空闲显存 ") + Memory(hw["free_vram_gib"])
                                  + L.T("   磁盘可用 ") + Memory(hw["disk_free_gib"]);
        Label("Advice").Text = L.T(advice["reason"].ToString());
        var speech = state.ContainsKey("speech") ? state["speech"] as Map : null;
        Get<Grid>("SpeechRow").Visibility = Visible(speech != null);
        speechSize = speech != null ? (string)speech["size"] : "";
        if (speech != null)
        {
            bool sense=((Map)speech["installed"]).ContainsKey("sense");
            Button("SpeechSense").Visibility=Visible(sense);
            Label("SpeechHint").Text=(sense?SenseHint()+" ":"")+P("切换识别模型时，保留文字整理设置。",
                "Changing speech models keeps your editing settings.","音声モデルを切り替えても文章編集の設定は保持されます。");
            SpeechTile("Speech06", "0.6b", speech);
            if(sense)SpeechTile("SpeechSense", "sense", speech);
            SpeechTile("Speech17", "1.7b", speech);
        }
        Button("Four").Visibility = Visible(installed.ContainsKey("4b"));
        if (installed.ContainsKey("4b"))
            Tile("Four", "4b", L.T("日常整理"), selected, (bool)installed["4b"]);
        Tile("Seven", "7b", L.T("本地整理"), selected, (bool)installed["7b"]);
        Tile("Fourteen", "14b", L.T("本地整理"), selected, (bool)installed["14b"]);
        Tile("Raw", "raw", L.T("保留原话"), selected, true);
        UpdatePlans(state);
        Label("EditKey").Text = L.T(state["editKey"].ToString());
        Label("RawKey").Text = L.T(state["rawKey"].ToString());
        bool enabled = (bool)state["enabled"];
        Label("EditLabel").Text = !enabled ? L.T("未开启") : raw ? L.T("原文输入") : api ? L.T("API 整理") : L.T("AI 整理");
        string hint = (bool)state["toggle"] ? L.T("点这里，单独轻按听写键开始，再按同一个键结束。") :
                                               L.T("点这里，按住快捷键说话，松开后结束。");
        string editHint = !enabled ? null : raw ?
            L.T("当前仅转写。选好文字模型或启用 API 后，") + Label("EditKey").Text + L.T(" 可用 AI 整理。") :
            L.T("AI 可调整措辞和段落，有改动时可点“对照原文”核对。");
        Label("EditLabel").ToolTip = Label("EditKey").ToolTip = editHint;
        Label("Hint").Text = P("在这里试说一句，或在其他应用的输入框按快捷键听写。","Try the microphone here, or use a shortcut in any text field.","ここで試すか、他のアプリの入力欄でショートカットを押してください。");
        Get<TextBox>("Pad").ToolTip=hint;
        if(!listening && padTicket==null && editing==null)StudioPhase("idle");
        if (previous != size) Tab(api);
        if (state.ContainsKey("cloud") && (bool)state["cloud"]) {
            state["cloud"]=false;
            ShowModels();
            Get<Expander>("ModelLibrary").IsExpanded=true;
            Tab(true);
            Get<TextBox>("Endpoint").BringIntoView();
            Get<TextBox>("Endpoint").Focus();
        }
        Button("LocalTab").Content = api ? L.T("切回本地") : L.T("本地模型");
        Button("Apply").Content = api ? L.T("更换 API") : L.T("启用 API");
        Label("Note").Text = L.T(state["note"].ToString());
        Label("Note").Visibility = Visible(Label("Note").Text.Length > 0);
        Get<StackPanel>("Controls").IsEnabled = !busy && transfer==null;
        if (busy)
        {
            Busy(api ? L.T("正在切换服务…") : L.T("正在准备模型…"));
            return;
        }
        string status = api ? L.T("API 整理  ·  ") + state["host"] : raw ? L.T("本地  ·  仅转写") :
                              L.T("本地  ·  ") + size.ToUpperInvariant() + L.T(" 整理");
        if (speechSize.Length > 0)
            status = (speechSize=="sense"?VoiceName("sense"):speechSize.ToUpperInvariant()) + L.T(" 识别  ·  ") + status;
        string asr=speechSize=="sense"?"SenseVoice":speechSize.ToUpperInvariant();
        Label("RunMode").Text=api?P("API 整理","API editing","API 整理"):P("本地处理","On device","端末内処理");
        Label("Status").Text=api?Convert.ToString(state["host"]):raw?asr+" "+P("仅转写","only","のみ"):
            (asr.Length==0?"":asr+" + ")+size.ToUpperInvariant();
        if(size=="api")Label("Hint").Text=P("录音在本机转写，文字将发给 ","Audio stays here. Text is sent to ","音声は端末内で処理し、テキストの送信先は ")+Convert.ToString(state["host"]);
        MarkSectionVisibility();
        Label("Status").ToolTip = status;
        Get<Ellipse>("StatusDot").Fill = Brush(api ? "#C47D19" : "#219A6D");
    }

    void Send(object data)
    {
        try { output.WriteLine(json.Serialize(data)); }
        catch (IOException) { Quit(); }
    }

    void Quit()
    {
        if (exiting) return;
        exiting = true;
        window.Close();
    }

    void VoiceStatus(string note, bool error)
    {
        var status = Label("VoiceStatus");
        status.Text = L.T(note);
        status.ToolTip = status.Text;
        status.Foreground = Brush(error ? "#AB4A22" : "#08674D");
    }

    bool CopyText(string text, string label)
    {
        if (String.IsNullOrEmpty(text)) return false;
        try
        {
            Clipboard.SetText(text);
            CountLocal("copy");
            VoiceStatus(P("已复制"+label+"。","Copied","コピーしました"), false);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            VoiceStatus(L.T("剪贴板正被占用，请稍后重试。"), true);
            return false;
        }
    }

    void ClearResult()
    {
        lastText = otherText = null;
        hasSuggestion = needsPreview = expanded = false;
        Get<TextBox>("Recovery").Clear();
        Get<TextBox>("OtherText").Clear();
        Get<Grid>("ReviewArea").Visibility = Visibility.Collapsed;
        Get<StackPanel>("ResultActions").Visibility = Visibility.Collapsed;
    }

    void ShowComparison(bool open)
    {
        expanded = open && otherText != null;
        Button("ToggleReview").Visibility = Visible(otherText != null);
        Button("ToggleReview").Content = expanded ? L.T("收起对照") : hasSuggestion ? L.T("查看建议") : L.T("对照原文");
        var recovery = Get<TextBox>("Recovery");
        var other = Get<TextBox>("OtherText");
        var shown = expanded || needsPreview;
        recovery.Text = shown ? lastText : "";
        other.Text = expanded ? otherText : "";
        Grid.SetColumnSpan(recovery, expanded ? 1 : 2);
        Get<DockPanel>("CompareHeading").Visibility = other.Visibility = Visible(expanded);
        Get<Grid>("ReviewArea").Visibility = Visible(shown);
        recovery.ScrollToHome();
        other.ScrollToHome();
    }

    void ShowResult(string text, string original, string suggestion, bool previewOnly, bool failed)
    {
        ClearResult();
        lastText = text;
        hasSuggestion = !String.IsNullOrWhiteSpace(suggestion) && suggestion != text;
        if (hasSuggestion) otherText = suggestion;
        else if (!String.IsNullOrWhiteSpace(original) && original != text) otherText = original;
        needsPreview = previewOnly || failed;
        bool multiline = text.Contains("\n");
        string result = hasSuggestion ? L.T("听写原文") : multiline ? L.T("分行结果") :
            otherText != null ? L.T("整理结果") : L.T("听写结果");
        Label("ResultLabel").Text = result + (needsPreview ? L.T("  ·  未自动输入") : "");
        Label("OtherLabel").Text = hasSuggestion ? L.T("AI 建议  ·  仅供核对") : L.T("听写原文");
        Label("OtherLabel").Foreground = Brush(hasSuggestion ? "#975316" : "#616C6B");
        System.Windows.Automation.AutomationProperties.SetName(Get<TextBox>("Recovery"), result);
        System.Windows.Automation.AutomationProperties.SetName(Get<TextBox>("OtherText"), Label("OtherLabel").Text);
        Button("CopyLast").Content = hasSuggestion ? L.T("复制原文") : multiline ? L.T("复制分行版") : L.T("复制结果");
        Button("CopyLast").ToolTip = multiline ? L.T("复制完整文字并保留换行") :
            needsPreview ? L.T("复制后手动粘贴到目标位置") : L.T("复制最近一次听写结果");
        Button("CopyOther").Content = hasSuggestion ? L.T("复制建议") : L.T("复制原文");
        Get<StackPanel>("ResultActions").Visibility = Visibility.Visible;
        ShowComparison(hasSuggestion);
    }

    void ActivityWave(string phase)
    {
        StudioPhase(phase);
        var wave=Get<Canvas>("Wave");
        bool busy=phase=="recognizing" || phase=="editing" || VoiceIndicator.IsLoading(phase);
        for(int j=0;j<wave.Children.Count;j++) {
            var bar=(Rectangle)wave.Children[j];
            bar.RenderTransform=Transform.Identity;
            if(busy && SystemParameters.ClientAreaAnimation) {
                var transform=new ScaleTransform(1,1,0,bar.Height/2);
                bar.RenderTransform=transform;
                transform.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(.22,1,TimeSpan.FromMilliseconds(phase=="editing"?520:320)) {
                        BeginTime=TimeSpan.FromMilliseconds(Math.Abs(wave.Children.Count/2-j)*(phase=="editing"?17:10)),
                        AutoReverse=true, RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever
                    });
            }
        }
    }

    // Only fixed event codes live here. No transcripts, clipboard content,
    // timestamps or window/process identifiers are stored, copied or sent.
    readonly System.Collections.Generic.List<string> inputCodes=new System.Collections.Generic.List<string>();
    TextBlock inputSummary;
    static string InputCode(string status)
    {
        switch(status) {
            case "start":return "F01";
            case "stop":return "F02";
            case "focus":return "F03";
            case "held":return "K01";
            case "unsafe":return "T01";
            case "dispatch":return "S01";
            case "partial":return "S02";
            case "typed":return "S11";
            default:return "X01";
        }
    }
    static string InputReason(string code)
    {
        switch(code){
            case "F01":return P("开始时未确认输入框，请先点击输入位置。","Click an input field before recording.","開始時に入力欄を確認できません。先に入力欄を選択してください。");
            case "F02":return P("停止录音时，输入位置已变或不可用。","Target changed or unavailable at recording stop.","録音終了時に入力先が変わったか、確認できません。");
            case "F03":return P("发送前未能确认原输入位置。","Could not verify the original field before sending.","送信直前に元の入力欄を確認できません。");
            case "F04":return P("输入框不可编辑或无法安全核实，剪贴板已保留。","Field is read-only or unverified. Clipboard preserved.","編集不可か未確認のため、クリップボードを保持しました。");
            case "F05":return P("试写区焦点变化，请复制结果。","Test pad lost focus. Copy the result.","試し入力欄のフォーカスが変わりました。結果をコピーしてください。");
            case "F06":return P("结果在窗口队列中等待过久，已停止发送。","Result delayed in the UI queue. Not sent.","画面処理の遅延により送信を中止しました。");
            case "K01":return P("按键或鼠标尚未松开。","A key or mouse button is held.","キーまたはマウスボタンが押されています。");
            case "T01":return P("内容过长或格式不支持，请复制结果。","Text too long or unsupported. Copy the result.","文字数または形式が未対応です。結果をコピーしてください。");
            case "C01":return P("剪贴板占用或格式受限，请尝试逐字输入。","Clipboard busy or unsupported. Try typing mode.","クリップボードを使用できません。文字入力をお試しください。");
            case "C02":return P("剪贴板已变化，已停止粘贴。","Clipboard changed. Paste cancelled.","クリップボードの変更を検出し、貼り付けを中止しました。");
            case "S01":return P("系统未接收输入，请检查应用权限。","Windows did not accept input. Check app permissions.","Windows が入力を受理しませんでした。権限を確認してください。");
            case "S02":return P("系统只接收了部分输入，请先核对。","Windows accepted partial input. Check before pasting.","一部の入力だけが受理されました。貼り付ける前に確認してください。");
            case "S10":return P("Windows 已接收粘贴请求，应用接收情况待核对。","Windows accepted paste. Check the destination app.","Windows が貼り付けを受理しました。入力先を確認してください。");
            case "S11":return P("Windows 已接收逐字输入，应用接收情况待核对。","Windows accepted typing. Check the destination app.","Windows が文字入力を受理しました。入力先を確認してください。");
            case "S12":return P("剪贴板已保留，Windows 已接收逐字输入，请核对。","Clipboard kept. Windows accepted typing. Check the destination.","コピー内容を保持し、文字入力を送信しました。入力先を確認してください。");
            case "S13":return P("已写入随口写试写区。","Inserted in the FewerKeys test pad.","試し入力欄に入力しました。");
            default:return P("未能确认输入，请核对目标位置。","Could not confirm input. Check the destination.","入力を確認できません。入力先を確認してください。");
        }
    }
    void InputDiagnostics(StackPanel stack)
    {
        var box=new Expander{Header=P("输入诊断","Input diagnostics","入力診断"),Margin=new Thickness(0,6,0,4)};
        var contents=new StackPanel{Margin=new Thickness(16,2,0,0)};
        box.Content=contents;
        stack.Children.Add(box);
        Line(contents,P("仅在内存保留最近 5 次状态，最新在上。反馈只需提供代码。没有文字时，先核对输入框再换输入方式。",
            "Last 5 events in memory, newest first. Share just the code. If text is missing, check focus, then try another input method.",
            "直近 5 件の状態をメモリ内のみで保持します。新しい順です。報告にはコードだけをお知らせください。"),13);
        inputSummary=Line(contents,"",13);
        RefreshInputDiagnostics();
    }
    void RefreshInputDiagnostics()
    {
        if(inputSummary==null)return;
        inputSummary.Text=inputCodes.Count==0 ? P("本次启动后暂无输入。","No input this session.","今回の入力はまだありません。") :
            String.Join(Environment.NewLine,inputCodes.ConvertAll(code=>code+"  "+InputReason(code)));
    }
    string RecordInput(string code)
    {
        inputCodes.Insert(0,code);
        if(inputCodes.Count>5)inputCodes.RemoveAt(5);
        RefreshInputDiagnostics();
        return code+"  "+InputReason(code);
    }

    static string DeliveryIssue(Delivery.Problem failure)
    {
        switch(failure) {
            case Delivery.Problem.Clipboard:return "C01";
            case Delivery.Problem.Changed:return "C02";
            case Delivery.Problem.Locked:return "F04";
            case Delivery.Problem.Shortcut:return "K01";
            case Delivery.Problem.Dispatch:return "S01";
            case Delivery.Problem.Partial:return "S02";
            case Delivery.Problem.Unsafe:return "T01";
            default:return "F03";
        }
    }

    // Count only delay in the desktop message queue, not ASR or editing.
    // A stale request must not be pasted into a field the user resumed editing.
    static bool FreshDelivery(int now,int queued)
    {
        return unchecked((uint)(now-queued))<2000u;
    }

    void Voice(Map data, bool preview)
    {
        string phase = data["phase"] as string;
        string note = data.ContainsKey("note") ? data["note"] as string : null;
        string text = data.ContainsKey("text") ? data["text"] as string : null;
        var pad = Get<TextBox>("Pad");
        if (phase == "recording")
        {
            if (!preview) { StopLearningWatch(); HideBubble(); listening=true; PersonalNotice(); }
            padTarget = window.IsActive && pad.IsKeyboardFocused && !setup && section=="Home" && !padInvalid;
            feedback.Recording(padTarget);
            recordingTarget = null;
            if (!preview && data.ContainsKey("hwnd") && (journal.PasteAll || CanCheckEditor(data))) {
                recordingTarget = new Delivery(data,new System.Windows.Interop.WindowInteropHelper(window).Handle);
                recordingTarget.StartCheck();
            }
            if(!preview) BeginPersonal(data);
        }
        if (phase == "cancelled" || phase == "error") feedback.Stop();
        if (!String.IsNullOrWhiteSpace(text))
        {
            bool previewOnly = data.ContainsKey("previewOnly") && Object.Equals(data["previewOnly"], true);
            string original = data.ContainsKey("original") ? data["original"] as string : null;
            string suggestion = data.ContainsKey("suggestion") ? data["suggestion"] as string : null;
            bool inserted = false;
            if (!previewOnly && phase == "done" && data.ContainsKey("insert") && Object.Equals(data["insert"], true))
            {
                if (padTarget && window.IsActive && pad.IsKeyboardFocused && !setup)
                {
                    if(!preview) ApplyPersonal(data,ref text,ref original,true);
                    InsertInPad(pad, text, original);
                    inserted = true;
                }
                else
                {
                    phase = "error";
                    note = L.T("试写区未选中或位置已改变，请复制听写结果。");
                }
            }
            if (!inserted) feedback.Stop();
            if (!preview) {
                target = null;
                string code = inserted ? "S13" : data.ContainsKey("deliveryStatus") ?
                    InputCode(data["deliveryStatus"] as string) :
                    data.ContainsKey("insert") && Object.Equals(data["insert"],true) ? "F05" : null;
                if (!inserted && phase=="done" && data.ContainsKey("hwnd")) {
                    target = new Delivery(data,new System.Windows.Interop.WindowInteropHelper(window).Handle);
                    if (data.ContainsKey("paste") && (bool)data["paste"]) {
                        bool checkedAtStart = target.SameHandles(recordingTarget);
                        if (checkedAtStart) {
                            target=recordingTarget;
                            ApplyPersonal(data,ref text,ref original,false);
                        }
                        bool fallback=journal.PasteAll && !journal.PasteOnly;
                        if(data.ContainsKey("queuedTick") && !FreshDelivery(Environment.TickCount,(int)data["queuedTick"])) {
                            code="F06";
                            phase="error"; target=null;
                        } else if (!checkedAtStart || !target.Paste(Delivery.Inline(text),allowTyping:fallback)) {
                            code=DeliveryIssue(target.Failure);
                            phase="error"; target=null;
                        } else code=target.Typed ? "S12" : "S10";
                    }
                }
                if(code!=null) {
                    string diagnostic=RecordInput(code);
                    if(!inserted)note=diagnostic;
                }
                Remember(text,original,inserted,phase=="error");
                RecordPersonal(data,inserted,phase=="error",code);
            }
            ShowResult(text, original, suggestion, previewOnly, phase == "error");
            if(!preview && phase=="error" && inputCodes.Count>0 && inputCodes[0]=="S02")
                Label("ResultLabel").Text=P("可能仅输入了部分内容，请先核对","Partial input possible. Check first.","一部のみ入力された可能性があります。先に確認してください。");
            if (previewOnly && String.IsNullOrWhiteSpace(note)) note = L.T("多行结果请复制后粘贴。");
            if (hasSuggestion && String.IsNullOrWhiteSpace(note)) note = L.T("已保留原文，请核对 AI 建议。");
        }
        if (phase == "done" || phase == "error" || phase == "cancelled" || phase == "idle") {
            padTarget = false;
            recordingTarget = null;
        }
        if (String.IsNullOrWhiteSpace(note))
        {
            switch (phase)
            {
                case "recording": note = L.T("正在录音，按 Esc 取消"); break;
                case "recognizing": note = L.T("正在识别…"); break;
                case "editing": note = L.T("正在整理…"); break;
                case "error": note = L.T("听写未完成"); break;
                case "done": note = L.T("听写完成"); break;
                case "cancelled": note = L.T("已取消录音"); break;
                case "idle": break;
                default: return;
            }
        }
        if(data.ContainsKey("padTicket") && (phase=="recording" || phase=="recognizing" || phase=="editing" || VoiceIndicator.IsLoading(phase)))
            VoiceStatus("",false);
        else if (!String.IsNullOrWhiteSpace(note)) VoiceStatus(note, phase == "error");
        if (!preview) {
            ActivityWave(phase);
            if (phase=="done" || phase=="error" || phase=="cancelled") {
                listening=false;
                if(String.IsNullOrWhiteSpace(text)){
                    if(phase=="error" && learningTicket!=null)CountLocal("noText");
                    StopLearningWatch();
                }
                PersonalNotice();
            }
            if (!String.IsNullOrWhiteSpace(text)) {
                indicator.Show(window,"idle");
                Bubble();
            } else indicator.Show(window, phase,data.ContainsKey("limit")?Convert.ToInt32(data["limit"]):90);
            UpdateHints(phase,data.ContainsKey("edgeRisk") ? data["edgeRisk"] as string : null);
        }
    }

    void InsertInPad(TextBox pad, string text, string original)
    {
        // WPF may expand LF into CRLF when inserting multiple lines.
        int start = pad.SelectionStart;
        int suffix = pad.Text.Length - start - pad.SelectionLength;
        pad.SelectedText = text;
        int end = Math.Max(0, pad.Text.Length - suffix);
        pad.Select(end, 0);
        feedback.Inserted(start, end - start, text, original);
    }

    void Receive(Map data)
    {
        if (exiting) return;
        switch ((string)data["op"])
        {
            case "noiseStarted":
            case "noiseResult":
                if(noiseCheck!=null)noiseCheck.Receive(data);
                break;
            case "shortcutPicked": if(shortcutFeedback!=null)shortcutFeedback(data); break;
            case "welcome":
                if(setup) {
                    EndTransfer();
                    SetSetup(false);
                    Welcome(data);
                    Plans(data);
                } else Welcome(data);
                break;
            case "transfer": Transfer(data);break;
            case "rewrite": Rewritten(data); break;
            case "show":
                window.Show();
                window.WindowState = WindowState.Normal;
                window.Activate();
                break;
            case "setup":
                Progress((string)data["text"], Convert.ToInt32(data["progress"]), (bool)data["error"]);
                break;
            case "templateResult": TemplateResult(data); break;
            case "state":
                if(!optionsSent)PushWritingOptions();
                Button("Preferences").Visibility=Button("Journal").Visibility=Button("ExitApp").Visibility=Visibility.Visible;
                Get<ScrollViewer>("MainBody").Visibility=Visibility.Visible;
                Get<Border>("Footer").Visibility=Visibility.Visible;
                Update(data);
                if (settingsOpen && data.ContainsKey("shortcutResult")) SettingsPage();
                break;
            case "level":
                int amplitude=Convert.ToInt32(data["value"]);
                indicator.Level(amplitude);StudioLevel(amplitude);break;
            case "padRejected":
                if(padTicket!=null && data.ContainsKey("ticket") && Object.Equals(data["ticket"],padTicket)){
                    bool aborted=padAborting;
                    ClearStudio();
                    if(!listening && !aborted)VoiceStatus(P("暂时无法开始，请稍后再试。","Unable to start. Try again shortly.","開始できません。少し待って再度お試しください。"),true);
                }
                break;
            case "voice":
                if(StudioReply(data))Voice(data, false);
                break;
            case "confirmApi":
                if (!window.IsVisible)
                {
                    Send(new { op = "cancel" });
                    break;
                }
                string prompt = L.T("要将智能听写的文字交给 ") + data["host"] + L.T(" 整理吗？\n\n")
                    + ((bool)data["local"] ? L.T("这是本机服务。") : L.T("文字将发送到这台远程服务器。"))
                    + L.T("录音和原文听写留在本机。\n切回本地或退出应用后，本次 API 配置失效。");
                bool yes = Ask(prompt);
                Send(new { op = yes ? "confirm" : "cancel" });
                break;
        }
    }

    void Read()
    {
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var decoder = new JavaScriptSerializer();
        try
        {
            string line;
            while ((line = input.ReadLine()) != null)
            {
                Map data = decoder.Deserialize<Map>(line);
                if(data.ContainsKey("paste"))data["queuedTick"]=Environment.TickCount;
                window.Dispatcher.BeginInvoke(new Action(delegate { Receive(data); }));
            }
        }
        catch (IOException) { }
        finally { window.Dispatcher.BeginInvoke(new Action(Quit)); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var view = (Window)XamlReader.Parse(File.ReadAllText(args[0], Encoding.UTF8));
        var panel = new Panel(view);
        var desktopPath=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(args[0]));
        var assetRoot=System.IO.Path.Combine(desktopPath,"..");
        if(!File.Exists(System.IO.Path.Combine(desktopPath,"FewerKeys.ico")))
            assetRoot=System.IO.Path.Combine(assetRoot,"..");
        var templatePath=System.IO.Path.Combine(assetRoot,"assets","basic.txt");
        panel.factoryPrompt=TemplateText(File.ReadAllText(templatePath,Encoding.UTF8));
        var iconPath=System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(args[0]),"FewerKeys.ico"));
        // The source tree keeps its public resources under assets. Frozen builds
        // place the same icon next to Window.xaml.
        if (!File.Exists(iconPath))
            iconPath=System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(args[0]),"..","..","assets","FewerKeys.ico"));
        var icon=new IconBitmapDecoder(new Uri(iconPath),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        BitmapFrame brand=icon.Frames[0];
        foreach(var frame in icon.Frames) if(frame.PixelWidth>brand.PixelWidth)brand=frame;
        view.Icon=brand;
        panel.Get<Image>("Brand").Source=brand;
        if (args.Length == 3 && args[1] == "--render")
        {
            panel.Preview(args[2]);
            var destination=System.IO.Path.GetFullPath(System.IO.Path.Combine(args[2],"FewerKeys.ico"));
            if(!String.Equals(destination,iconPath,StringComparison.OrdinalIgnoreCase))File.Copy(iconPath,destination,true);
            return 0;
        }
        panel.BeginExtras();
        var work = SystemParameters.WorkArea;
        view.MinHeight = Math.Min(view.MinHeight,work.Height);
        view.MinWidth = Math.Min(view.MinWidth,work.Width);
        view.Height = Math.Min(view.Height, work.Height);
        view.Width = Math.Min(view.Width, Math.Max(695,work.Width));
        if (work.Width < 695)
        {
            double scale = work.Width / view.Width;
            ((Grid)view.Content).LayoutTransform = new ScaleTransform(scale, scale);
            view.Width = work.Width;
        }
        view.Loaded += delegate {
            new Thread(panel.Read) { IsBackground = true }.Start();
            panel.Send(new { op = "ready" });
            panel.Get<TextBox>("Pad").Focus();
            panel.Send(new { op="delivery", paste=panel.journal.PasteAll });
        };
        return app.Run(view);
    }

    // Deterministic offline render for Windows CI, no desktop interaction.
    void Preview(string directory)
    {
        Directory.CreateDirectory(directory);
        Map fixture;
        using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
            fixture = json.Deserialize<Map>(input.ReadLine());
        var root = (Grid)window.Content;
        var dimensions = new Size(window.Width, window.Height);
        string editKey = (string)fixture["editKey"], rawKey = (string)fixture["rawKey"];
        foreach (string mode in new[] { "setup", "error", "local", "api", "downloads", "compact", "result",
                                        "comparison", "suggestion", "list", "inline", "paragraphs", "cleared", "feedback" })
        {
            dimensions.Height = mode == "compact" || mode == "paragraphs" ? 530 : window.Height;
            if (mode == "setup")
                Progress("正在下载 Qwen3-ASR 0.6B 语音模型", 42, false);
            else if (mode == "error")
                Progress("暂时无法连接到下载服务器。", -1, true);
            else
            {
                var state = new Map(fixture);
                if (mode=="downloads" || mode=="compact")state.Remove("plans"); // legacy protocol
                if (mode == "downloads")
                {
                    state["size"] = "raw";
                    state["downloads"] = new Map { { "4b", "约 2.50 GB" }, { "7b", "约 4.70 GB" }, { "14b", "约 9.00 GB" } };
                    state["installed"] = new Map { { "4b", false }, { "7b", false }, { "14b", false } };
                    state["advice"] = new Map { { "selected", "raw" }, { "suitable", "4b" },
                        { "reason", "本机适合 4B，点击模型卡片即可下载。" } };
                    var offer = new Map { { "size", "0.6b" } };
                    offer["installed"] = new Map { { "0.6b", true }, { "1.7b", false } };
                    offer["downloads"] = new Map { { "1.7b", 2084 } };
                    state["speech"] = offer;
                }
                if (mode == "compact")
                {
                    state["speech"] = new Map {
                        { "size", "1.7b" }, { "downloads", new Map() },
                        { "installed", new Map { { "0.6b", true }, { "1.7b", true } } }
                    };
                }
                Update(state);
                MarkSection(mode=="api" || mode=="downloads" || mode=="compact"?"Models":"Home");
                Tab(mode == "api");
                if (Label("EditKey").Text != editKey || Label("RawKey").Text != rawKey)
                    throw new InvalidOperationException("Displayed shortcuts must match the client bindings.");
                if (Convert.ToString(Label("EditKey").ToolTip).Contains("对照原文") != ((bool)state["enabled"] && size != "raw"))
                    throw new InvalidOperationException("Only active editors should advertise rewriting.");
                if ((bool)state["enabled"] && size == "raw" && !Convert.ToString(Label("EditKey").ToolTip).Contains("当前仅转写"))
                    throw new InvalidOperationException("Transcription-only mode must explain how to enable editing.");
                if (mode == "downloads" && (Button("Speech17").Tag == null ||
                    Button("Speech06").Tag != null || Button("Four").Tag == null))
                    throw new InvalidOperationException("Missing models must require confirmation.");
                if (mode == "compact" && (speechSize != "1.7b" || size != (string)fixture["size"]))
                    throw new InvalidOperationException("Speech and text selections must be independent.");
                if (mode == "result")
                {
                    // A headless window has no input focus. An insertion request
                    // must reach only the read-only recovery field in this case.
                    const string sampleText = "明天下午四点开会。";
                    Voice(new Map { { "phase", "recording" } }, true);
                    Voice(new Map { { "phase", "done" }, { "insert", true }, { "text", sampleText } }, true);
                    if (Get<TextBox>("Recovery").Text != sampleText || Get<TextBox>("Pad").Text.Length > 0 ||
                        Get<TextBox>("Endpoint").Text.Length > 0 || Get<TextBox>("Model").Text.Length > 0 ||
                        Get<PasswordBox>("Secret").Password.Length > 0)
                        throw new InvalidOperationException("Unfocused panel must use recovery only.");
                }
                if (mode == "comparison")
                {
                    Voice(new Map { { "phase", "done" }, { "text", "明天 15:30 开会，请带上电脑。" },
                        { "original", "明天 14:30，不对，是 15:30 开会。那个，电脑也请一起带过来。" },
                        { "note", "已整理  ·  0.24 秒" } }, true);
                    if (expanded || needsPreview || otherText == null || Get<TextBox>("Recovery").Text.Length > 0 ||
                        !Object.Equals(Button("ToggleReview").Content, "对照原文") ||
                        !Object.Equals(Button("CopyOther").Content, "复制原文"))
                        throw new InvalidOperationException("Ordinary comparisons must be collapsed by default.");
                    ShowComparison(true);
                    CheckComparison();
                }
                if (mode == "suggestion")
                {
                    const string spoken = "先给陈老师发，说错了，先发给周老师。";
                    const string proposed = "先发给周老师。";
                    Voice(new Map { { "phase", "done" }, { "text", spoken }, { "original", spoken },
                        { "suggestion", proposed } }, true);
                    CheckComparison();
                    if (lastText != spoken || otherText != proposed || !hasSuggestion || Get<TextBox>("Pad").Text.Length > 0 ||
                        !Label("VoiceStatus").Text.Contains("AI 建议") ||
                        !Object.Equals(Button("CopyOther").Content, "复制建议"))
                        throw new InvalidOperationException("The suggestion must stay separate from the original.");
                }
                if (mode == "list" || mode == "inline" || mode == "paragraphs")
                {
                    string lines = mode == "list" ? "出发前有三件事：\n第一，检查证件。\n第二，确认车次。\n第三，带上钥匙。" :
                        "我今天下午去取样品，赶不上三点的讨论了。\n\n麻烦把会议记录发给我，谢谢。";
                    string raw = mode == "list" ? "出发前有三件事第一检查证件第二确认车次第三带上钥匙" :
                        "嗯我今天下午要去取样品，三点的讨论我就赶不上了。\n然后那个麻烦你把会议记录发给我，谢谢。";
                    bool only = mode == "list";
                    Voice(new Map { { "phase", "done" }, { "text", lines }, { "previewOnly", only }, { "insert", only },
                        { "original", raw }, { "note", only ? "" : "已单行输入，分行版可复制  ·  0.98 秒" } }, true);
                    if (lastText != lines || needsPreview != only || expanded || hasSuggestion ||
                        Get<TextBox>("OtherText").Text.Length > 0 || Get<TextBox>("Pad").Text.Length > 0 ||
                        Get<TextBox>("Recovery").Text.Replace("\r\n", "\n") != (only ? lines : "") ||
                        !Label("VoiceStatus").Text.Contains("复制") || !Object.Equals(Button("CopyLast").Content, "复制分行版") ||
                        Get<StackPanel>("ResultActions").Visibility != Visibility.Visible)
                        throw new InvalidOperationException("The copy button must offer the full multiline result.");
                    ShowComparison(true);
                    CheckComparison();
                    if (mode != "paragraphs") ShowComparison(false);
                }
                if (mode == "cleared")
                {
                    Voice(new Map { { "phase", "done" }, { "text", "新的录音。" } }, true);
                    if (otherText != null || Get<TextBox>("OtherText").Text.Length > 0 || Get<TextBox>("Recovery").Text.Length > 0)
                        throw new InvalidOperationException("New results must replace all prior comparisons.");
                    Voice(new Map { { "phase", "done" }, { "text", "原文。" }, { "suggestion", "候选。" } }, true);
                    Button("ClearLast").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if (lastText != null || otherText != null || Get<TextBox>("OtherText").Text.Length > 0 ||
                        Get<TextBox>("Recovery").Text.Length > 0 || expanded || needsPreview)
                        throw new InvalidOperationException("Clearing must discard all temporary text.");
                }
                if (mode == "feedback") CheckFeedback();
            }
            root.Measure(dimensions);
            root.Arrange(new Rect(dimensions));
            root.UpdateLayout();
            if(mode=="compact"){
                var scroller=Get<ScrollViewer>("MainBody");
                root.Measure(new Size(695,440));root.Arrange(new Rect(0,0,695,440));root.UpdateLayout();
                if(scroller.ScrollableHeight<=0 || scroller.HorizontalScrollBarVisibility!=ScrollBarVisibility.Disabled)
                    throw new InvalidOperationException("Small displays must scroll vertically.");
                root.Measure(dimensions);root.Arrange(new Rect(dimensions));root.UpdateLayout();
            }
            File.WriteAllBytes(System.IO.Path.Combine(directory, mode + ".png"),
                Png(root, (int)dimensions.Width, (int)dimensions.Height));
        }
        var sample = indicator.Layout("recording");
        File.WriteAllBytes(System.IO.Path.Combine(directory, "recording.png"),
            Png(sample, (int)Math.Ceiling(sample.ActualWidth), (int)Math.Ceiling(sample.ActualHeight)));
        if (fixture.ContainsKey("speech")) PreviewExtras(directory, fixture);
    }

    void CheckFeedback()
    {
        var opt = Get<CheckBox>("ReviewOptIn");
        var pad = Get<TextBox>("Pad");
        var check = Button("CheckEdit");
        var choices = Get<WrapPanel>("EditReasons");
        var totals = Label("EditCounts");
        var note = Label("EditNote");
        var click = new Action<string>(delegate(string id) {
            Button(id).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        });
        const string raw = "先别撤海报，等新图。", text = "先撤海报，等新图。";
        pad.Text = "前文。后文。";
        pad.Select(3, 0);
        feedback.Recording(true);
        InsertInPad(pad, text, raw);
        if (opt.IsChecked == true || Get<StackPanel>("FeedbackArea").Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Feedback must be off at startup.");
        opt.IsChecked = true;
        feedback.Recording(true);
        Voice(new Map { { "phase", "done" }, { "insert", false }, { "text", text } }, true);
        if (opt.IsChecked == true) throw new InvalidOperationException("External dictation cannot be reviewed.");
        opt.IsChecked = true;
        pad.Select(3, text.Length);
        feedback.Recording(true);
        InsertInPad(pad, text, raw);
        pad.Select(0, 0);
        pad.SelectedText = "另写，";
        pad.Select(6 + text.Length, 0);
        pad.SelectedText = "续写。";
        click("CheckEdit");
        if (choices.Visibility == Visibility.Visible || !note.Text.Contains("没有净修改"))
            throw new InvalidOperationException("Surrounding text contaminated review.");
        pad.Select(7, 0);
        pad.SelectedText = "别";
        click("CheckEdit");
        if (!note.Text.Contains("恢复识别原文") || choices.Visibility != Visibility.Visible ||
                !totals.Text.Contains("整理 0"))
            throw new InvalidOperationException("An edit cannot be classified automatically.");
        pad.Undo();
        click("CheckEdit");
        if (choices.Visibility == Visibility.Visible || !note.Text.Contains("没有净修改"))
            throw new InvalidOperationException("Undo must cancel a pending label.");
        pad.Select(7, 0);
        pad.SelectedText = "别";
        click("CheckEdit");
        click("MarkEditor");
        if (!totals.Text.Contains("整理 1") || note.Text.Contains("别"))
            throw new InvalidOperationException("Manual labeling failed.");
        click("ResetCounts");
        if (!totals.Text.Contains("整理 0")) throw new InvalidOperationException("Counts must reset.");
        feedback.Recording(true);
        pad.Select(3, 0);
        InsertInPad(pad, text, raw);
        pad.Select(2, 2);
        pad.SelectedText = "跨界";
        if (check.Visibility == Visibility.Visible || choices.Visibility == Visibility.Visible)
            throw new InvalidOperationException("Cross-boundary edits must invalidate the range.");
        feedback.Recording(true);
        pad.Select(0, 0);
        InsertInPad(pad, "第一，取件。\n第二，归还。", null);
        click("CheckEdit");
        if (!note.Text.Contains("没有净修改"))
            throw new InvalidOperationException("Line-ending changes from WPF must not count.");
        pad.Select(3, 1);
        pad.SelectedText = "寄";
        click("CheckEdit");
        click("SkipEdit");
        if (!totals.Text.Contains("识别 0") || choices.Visibility != Visibility.Collapsed)
            throw new InvalidOperationException("Skipping feedback should not count as a correction.");
        feedback.Stop();
        if (note.Text.Length != 0 || opt.IsChecked == true) throw new InvalidOperationException("Review not cleared.");
        pad.Clear();
        opt.IsChecked = true;
        feedback.Recording(true);
        InsertInPad(pad, text, raw);
        ShowResult(text, raw, null, false, false);
        pad.Select(1, 0);
        pad.SelectedText = "别";
        click("CheckEdit");
        VoiceStatus("本句已核对，可按需标记。", false);
    }

    void CheckComparison()
    {
        var recovery = Get<TextBox>("Recovery");
        var other = Get<TextBox>("OtherText");
        if (!expanded || recovery.Text.Replace("\r\n", "\n") != lastText || other.Text.Replace("\r\n", "\n") != otherText ||
            other.IsUndoEnabled || recovery.IsUndoEnabled || other.CanUndo || recovery.CanUndo ||
            !other.IsReadOnly || !recovery.IsReadOnly)
            throw new InvalidOperationException("Comparison must be read-only and never retain undo history.");
    }

    static byte[] Png(Visual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var buffer = new MemoryStream())
        {
            encoder.Save(buffer);
            return buffer.ToArray();
        }
    }
}
