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
internal sealed class Panel
{
    readonly Window window;
    readonly StreamWriter output;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly VoiceIndicator indicator = new VoiceIndicator();
    readonly PadFeedback feedback;
    bool exiting, setup, padTarget;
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
        var wave = Get<Canvas>("Wave");
        int[] heights = { 4, 9, 15, 10, 6, 13, 22, 37, 25, 16, 23, 42, 55, 38, 27, 19, 30, 22, 11, 7, 15, 23, 13, 8, 4 };
        for (int i = 0; i < heights.Length; i++)
        {
            double h = heights[i];
            var bar = new Rectangle { Width = 3.5, Height = h, RadiusX = 2, RadiusY = 2,
                                      Fill = Brush("#168365"), Opacity = 0.28 + h / 80 };
            Canvas.SetLeft(bar, i * 6);
            Canvas.SetTop(bar, (56 - h) / 2);
            wave.Children.Add(bar);
        }
        Get<Grid>("Caption").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
            if (e.LeftButton == MouseButtonState.Pressed) window.DragMove();
        };
        Button("CloseWindow").Click += delegate { window.Close(); };
        Button("ExitApp").Click += delegate { window.Close(); };
        Button("Minimize").Click += delegate { window.WindowState = WindowState.Minimized; };
        window.Closing += delegate {
            if (!exiting)
            {
                exiting = true;
                Send(new { op = "quit" });
            }
            indicator.Close();
            ClearResult();
            Get<PasswordBox>("Secret").Clear();
        };
        Button("CopyLast").Click += delegate { CopyText(lastText, hasSuggestion ? "原文" : "结果"); };
        Button("CopyOther").Click += delegate { CopyText(otherText, hasSuggestion ? "建议" : "原文"); };
        Button("ToggleReview").Click += delegate { ShowComparison(!expanded); };
        Button("ClearLast").Click += delegate {
            feedback.Stop();
            ClearResult();
            VoiceStatus("已清除暂存的听写结果。", false);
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
        Button("Refresh").Click += delegate { Busy("正在检测硬件…"); Send(new { op = "refresh" }); };
        Button("LocalTab").Click += delegate {
            Get<PasswordBox>("Secret").Clear();
            Tab(false);
            if (size == "api") Local(fallback);
        };
        Button("ApiTab").Click += delegate { Tab(true); };
        Button("Speech06").Click += delegate { Choose("Speech06", "0.6b", "Qwen3-ASR 0.6B", true); };
        Button("Speech17").Click += delegate { Choose("Speech17", "1.7b", "Qwen3-ASR 1.7B", true); };
        Button("Four").Click += delegate { Choose("Four", "4b", "Qwen3 4B Instruct 2507"); };
        Button("Seven").Click += delegate { Choose("Seven", "7b", "Qwen2.5 7B"); };
        Button("Fourteen").Click += delegate { Choose("Fourteen", "14b", "Qwen3 14B"); };
        Button("RetrySetup").Click += delegate {
            Progress("正在重试…", -1, false);
            Send(new { op = "retry" });
        };
        Button("CancelSetup").Click += delegate { window.Close(); };
        Button("Raw").Click += delegate { Local("raw"); };
        Button("Apply").Click += delegate {
            Busy("正在检查配置…");
            var secret = Get<PasswordBox>("Secret");
            Send(new { op = "prepare", @base = url.Text.Trim(), model = Get<TextBox>("Model").Text.Trim(),
                       key = secret.Password });
            secret.Clear();
        };
        Tab(false);
    }

    void Choose(string name, string target, string title, bool speech = false)
    {
        string amount = Button(name).Tag as string;
        if (amount == null)
        {
            if (!speech) Local(target);
            else if (target != speechSize)
            {
                Busy("正在切换语音识别模型…");
                Send(new { op = "speech", size = target });
            }
            return;
        }
        string prompt = "下载 " + title + " 到这台电脑？\n\n预计下载 " + amount
                      + "。请确认网络和磁盘空间充足。下载后会自动切换到此"
                      + (speech ? "语音识别" : "文字整理") + "模型。";
        if (MessageBox.Show(window, prompt, "下载本地模型", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Progress("正在准备下载 " + title + "…", -1, false);
        Send(new { op = speech ? "downloadSpeech" : "download", size = target });
    }

    void SetSetup(bool active)
    {
        if (active) feedback.Stop();
        setup = active;
        Get<ScrollViewer>("SetupOverlay").Visibility = Visible(active);
        Button("ExitApp").Visibility = Get<Border>("Footer").Visibility =
            Get<ScrollViewer>("MainBody").Visibility = Visible(!active);
        Button("CloseWindow").ToolTip = active ? "取消并退出" : "退出独立版";
    }

    void Progress(string message, int percent, bool error)
    {
        if (!setup) SetSetup(true);
        Label("SetupTitle").Text = error ? "准备未完成" : (size.Length == 0 ? "准备本地听写" : "准备本地模型");
        Label("SetupText").Text = message;
        Label("SetupIcon").Text = error ? "\uE7BA" : "\uE896";
        Label("SetupIcon").Foreground = Brush(error ? "#A44A24" : "#116E50");
        Get<Border>("SetupMark").Background = Brush(error ? "#FFF2E8" : "#E2F5ED");
        var progress = Get<ProgressBar>("SetupProgress");
        progress.IsIndeterminate = !error && percent < 0;
        progress.Value = Math.Max(0, Math.Min(100, percent));
        Get<DockPanel>("SetupTrack").Visibility = Visible(!error);
        Label("SetupPercent").Visibility = Visible(percent >= 0);
        Label("SetupPercent").Text = progress.Value + "%";
        Label("SetupHint").Text = error ? "请根据提示检查网络连接或可用磁盘空间，然后重试。" :
            "可以最小化窗口等待。完成后会自动返回听写界面。";
        Button("RetrySetup").Visibility = Visible(error);
        Button("CancelSetup").Content = error ? "退出" : "取消并退出";
        if (error) Button("RetrySetup").Focus();
    }

    void Local(string target)
    {
        if (size == target) return;
        Busy("正在切换本地模型…");
        Send(new { op = "local", size = target });
    }

    void Busy(string text)
    {
        Label("Status").Text = text;
        Get<StackPanel>("Controls").IsEnabled = false;
        Get<Ellipse>("StatusDot").Fill = Brush("#AA7925");
    }

    void Tab(bool api)
    {
        Get<StackPanel>("LocalPanel").Visibility = Visible(!api);
        Get<StackPanel>("ApiPanel").Visibility = Visible(api);
        Button("LocalTab").Background = api ? Brushes.Transparent : Brushes.White;
        Button("ApiTab").Background = api ? Brushes.White : Brushes.Transparent;
        Button("LocalTab").FontWeight = api ? FontWeights.Normal : FontWeights.Bold;
        Button("ApiTab").FontWeight = api ? FontWeights.Bold : FontWeights.Normal;
        Label("Note").Visibility = Visibility.Collapsed;
    }

    void SpeechTile(string name, string tag, string use, Map speech)
    {
        var button = Button(name);
        bool installed = Object.Equals(((Map)speech["installed"])[tag], true);
        bool selected = installed && tag == speechSize;
        var offers = (Map)speech["downloads"];
        int mib = !installed && offers.ContainsKey(tag) ? Convert.ToInt32(offers[tag]) : 0;
        string amount = mib >= 1024 ? (mib / 1024.0).ToString("0.0") + " GiB" : mib + " MiB";
        button.Tag = mib > 0 ? amount : null;
        button.IsEnabled = installed || mib > 0;
        button.Content = (selected ? "✓  " : "") + tag.ToUpperInvariant() + "  ·  " + (installed ? use :
            mib > 0 ? "下载 " + amount : "未安装");
        button.Background = selected ? Brush("#F0FAF5") : Brushes.White;
        button.BorderBrush = Brush(selected ? "#228263" : "#DBE0DE");
        button.Foreground = Brush(selected ? "#087153" : "#313938");
        button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        button.ToolTip = selected ? "当前使用的本地识别模型" : installed ? "仅切换语音识别，保留文字整理设置" :
            mib > 0 ? "确认下载并切换语音识别模型" : "此模型尚未安装";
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
        Label(name + "Detail").Text = installed ? (suggest ? "推荐  ·  " : "") + detail :
            available ? (suggest ? "推荐下载 · " : "下载 · ") + amount.Replace("约 ", "") : "未安装";
        Label(name + "Detail").Foreground = Brush(suggest || available ? "#047357" : "#606C68");
        button.IsEnabled = installed || available;
        button.ToolTip = installed ? "使用此模式" : available ? "确认下载 " + amount :
            "请按照安装说明配置 GGUF 和 llama.cpp，再点重新检测";
    }

    static string Memory(object number)
    {
        return number == null ? "未知" : Convert.ToDouble(number).ToString("0.#") + " GB";
    }

    void Update(Map state)
    {
        if (setup)
        {
            SetSetup(false);
            Get<TextBox>("Pad").Focus();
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
        Label("Hardware").Text = gpu + (hw["vram_gib"] == null ? "" : "  ·  " + Memory(hw["vram_gib"]) + " 显存")
                                 + "  ·  " + Memory(hw["ram_gib"]) + " 内存";
        Label("Hardware").ToolTip = hw["cpu"] + "\n" + hw["gpu"] + "\n检测时空闲显存 " + Memory(hw["free_vram_gib"])
                                  + "   磁盘可用 " + Memory(hw["disk_free_gib"]);
        Label("Advice").Text = advice["reason"].ToString();
        var speech = state.ContainsKey("speech") ? state["speech"] as Map : null;
        Get<Grid>("SpeechRow").Visibility = Visible(speech != null);
        speechSize = speech != null ? (string)speech["size"] : "";
        if (speech != null)
        {
            SpeechTile("Speech06", "0.6b", "日常", speech);
            SpeechTile("Speech17", "1.7b", "备选", speech);
        }
        Button("Four").Visibility = Visible(installed.ContainsKey("4b"));
        if (installed.ContainsKey("4b"))
            Tile("Four", "4b", "日常整理", selected, (bool)installed["4b"]);
        Tile("Seven", "7b", "本地整理", selected, (bool)installed["7b"]);
        Tile("Fourteen", "14b", "本地整理", selected, (bool)installed["14b"]);
        Tile("Raw", "raw", "保留原话", selected, true);
        Label("EditKey").Text = state["editKey"].ToString();
        Label("RawKey").Text = state["rawKey"].ToString();
        bool enabled = (bool)state["enabled"];
        Label("EditLabel").Text = !enabled ? "未开启" : raw ? "原文输入" : api ? "API 整理" : "AI 整理";
        string hint = (bool)state["toggle"] ? "点这里，单独轻按听写键开始，再按同一个键结束。" :
                                               "点这里，按住快捷键说话，松开后结束。";
        string editHint = !enabled ? null : raw ?
            "当前仅转写。选好文字模型或启用 API 后，" + Label("EditKey").Text + " 可用 AI 整理。" :
            "AI 可调整措辞和段落，有改动时可点“对照原文”核对。";
        Label("EditLabel").ToolTip = Label("EditKey").ToolTip = editHint;
        Label("Hint").Text = editHint == null ? hint : hint + "\n" + editHint;
        if (previous != size) Tab(api);
        Button("LocalTab").Content = api ? "切回本地" : "本地模型";
        Button("Apply").Content = api ? "更换 API" : "启用 API";
        Label("Note").Text = state["note"].ToString();
        Label("Note").Visibility = Visible(Label("Note").Text.Length > 0);
        Get<StackPanel>("Controls").IsEnabled = !busy;
        if (busy)
        {
            Busy(api ? "正在切换服务…" : "正在准备模型…");
            return;
        }
        string status = api ? "API 整理  ·  " + state["host"] : raw ? "本地  ·  仅转写" :
                              "本地  ·  " + size.ToUpperInvariant() + " 整理";
        if (speechSize.Length > 0)
            status = speechSize.ToUpperInvariant() + " 识别  ·  " + status;
        Label("Status").Text = status;
        Label("ClosingHint").Text = api ? "最小化后 API 仍会生效，关闭即退出" : "最小化后仍可听写，关闭即退出";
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
        status.Text = note;
        status.ToolTip = note;
        status.Foreground = Brush(error ? "#AB4A22" : "#08674D");
    }

    void CopyText(string text, string label)
    {
        if (String.IsNullOrEmpty(text)) return;
        try
        {
            Clipboard.SetText(text);
            VoiceStatus("已复制" + label + "。", false);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            VoiceStatus("剪贴板正被占用，请稍后重试。", true);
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
        Button("ToggleReview").Content = expanded ? "收起对照" : hasSuggestion ? "查看建议" : "对照原文";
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
        string result = hasSuggestion ? "听写原文" : multiline ? "分行结果" :
            otherText != null ? "整理结果" : "听写结果";
        Label("ResultLabel").Text = result + (needsPreview ? "  ·  未自动输入" : "");
        Label("OtherLabel").Text = hasSuggestion ? "AI 建议  ·  仅供核对" : "听写原文";
        Label("OtherLabel").Foreground = Brush(hasSuggestion ? "#975316" : "#616C6B");
        System.Windows.Automation.AutomationProperties.SetName(Get<TextBox>("Recovery"), result);
        System.Windows.Automation.AutomationProperties.SetName(Get<TextBox>("OtherText"), Label("OtherLabel").Text);
        Button("CopyLast").Content = hasSuggestion ? "复制原文" : multiline ? "复制分行版" : "复制结果";
        Button("CopyLast").ToolTip = multiline ? "复制完整文字并保留换行" :
            needsPreview ? "复制后手动粘贴到目标位置" : "复制最近一次听写结果";
        Button("CopyOther").Content = hasSuggestion ? "复制建议" : "复制原文";
        Get<StackPanel>("ResultActions").Visibility = Visibility.Visible;
        ShowComparison(hasSuggestion);
    }

    void Voice(Map data, bool preview)
    {
        string phase = data["phase"] as string;
        string note = data.ContainsKey("note") ? data["note"] as string : null;
        string text = data.ContainsKey("text") ? data["text"] as string : null;
        var pad = Get<TextBox>("Pad");
        if (phase == "recording")
        {
            padTarget = window.IsActive && pad.IsKeyboardFocused && !setup;
            feedback.Recording(padTarget);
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
                    InsertInPad(pad, text, original);
                    inserted = true;
                }
                else
                {
                    phase = "error";
                    note = "试写区未选中或位置已改变，请复制听写结果。";
                }
            }
            if (!inserted) feedback.Stop();
            ShowResult(text, original, suggestion, previewOnly, phase == "error");
            if (previewOnly && String.IsNullOrWhiteSpace(note)) note = "多行结果请复制后粘贴。";
            if (hasSuggestion && String.IsNullOrWhiteSpace(note)) note = "已保留原文，请核对 AI 建议。";
        }
        if (phase == "done" || phase == "error" || phase == "cancelled" || phase == "idle")
            padTarget = false;
        if (String.IsNullOrWhiteSpace(note))
        {
            switch (phase)
            {
                case "recording": note = "正在录音，按 Esc 取消"; break;
                case "recognizing": note = "正在识别…"; break;
                case "editing": note = "正在整理…"; break;
                case "error": note = "听写未完成"; break;
                case "done": note = "听写完成"; break;
                case "cancelled": note = "已取消录音"; break;
                case "idle": break;
                default: return;
            }
        }
        if (!String.IsNullOrWhiteSpace(note)) VoiceStatus(note, phase == "error");
        if (!preview) indicator.Show(window, phase, note);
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
            case "show":
                window.Show();
                window.WindowState = WindowState.Normal;
                window.Activate();
                break;
            case "setup":
                Progress((string)data["text"], Convert.ToInt32(data["progress"]), (bool)data["error"]);
                break;
            case "state":
                Update(data);
                break;
            case "voice":
                Voice(data, false);
                break;
            case "confirmApi":
                if (!window.IsVisible)
                {
                    Send(new { op = "cancel" });
                    break;
                }
                string prompt = "要将智能听写的文字交给 " + data["host"] + " 整理吗？\n\n"
                    + ((bool)data["local"] ? "这是本机服务。" : "文字将发送到这台远程服务器。")
                    + "录音和原文听写留在本机。\n切回本地或退出独立版后，本次 API 配置失效。";
                bool yes = MessageBox.Show(window, prompt, "启用本次 API 整理", MessageBoxButton.YesNo,
                                  MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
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
        if (args.Length == 3 && args[1] == "--render")
        {
            panel.Preview(args[2]);
            return 0;
        }
        var work = SystemParameters.WorkArea;
        view.Height = Math.Min(view.Height, work.Height);
        if (work.Width < view.Width)
        {
            double scale = work.Width / view.Width;
            ((Grid)view.Content).LayoutTransform = new ScaleTransform(scale, scale);
            view.Width = work.Width;
        }
        string icon = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(args[0]), "LocalVoice.ico");
        if (File.Exists(icon)) view.Icon = BitmapFrame.Create(new Uri(icon));
        view.Loaded += delegate {
            new Thread(panel.Read) { IsBackground = true }.Start();
            panel.Send(new { op = "ready" });
            panel.Get<TextBox>("Pad").Focus();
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
                Tab(mode == "api");
                if (Label("EditKey").Text != editKey || Label("RawKey").Text != rawKey)
                    throw new InvalidOperationException("Displayed shortcuts must match the client bindings.");
                if (Label("Hint").Text.Contains("对照原文") != ((bool)state["enabled"] && size != "raw"))
                    throw new InvalidOperationException("Only active editors should advertise rewriting.");
                if ((bool)state["enabled"] && size == "raw" && !Label("Hint").Text.Contains("当前仅转写"))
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
            if (mode == "compact" && Get<ScrollViewer>("MainBody").ScrollableHeight <= 0)
                throw new InvalidOperationException("Small displays must scroll.");
            File.WriteAllBytes(System.IO.Path.Combine(directory, mode + ".png"),
                Png(root, (int)dimensions.Width, (int)dimensions.Height));
        }
        var sample = indicator.Layout("recording", editKey + " 本地整理  ·  再按结束，Esc 取消");
        File.WriteAllBytes(System.IO.Path.Combine(directory, "recording.png"),
            Png(sample, (int)Math.Ceiling(sample.ActualWidth), (int)Math.Ceiling(sample.ActualHeight)));
        // Reuse the vector mark for the taskbar and shortcut.
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new VisualBrush(Get<Border>("Brand")), null, new Rect(0, 0, 128, 128));
        }
        byte[] bytes = Png(visual, 128, 128);
        using (var writer = new BinaryWriter(File.Create(System.IO.Path.Combine(directory, "LocalVoice.ico"))))
        {
            writer.Write(new byte[] { 0,0,1,0,1,0,128,128,0,0,1,0,32,0 });
            writer.Write(bytes.Length);
            writer.Write(22);
            writer.Write(bytes);
        }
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
