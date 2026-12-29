using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    TransferCard transfer;
    bool importedFile;

    static string ImportedMessage()
    {
        return P("模型已导入。选择对应组合后即可使用，缺少的运行组件将按需下载。",
            "Model imported. Select its setup to use it. Missing runtime files will download as needed.",
            "モデルを読み込みました。対応する構成を選ぶと、不足している実行環境を取得します。");
    }

    static string ImportTitle()
    {
        return P("导入本地模型","Import model","モデルを読み込む");
    }

    static string ImportHelp()
    {
        return P("选择模型库支持的 Qwen GGUF 文件。校验通过后保存在本机。",
            "Select a Qwen GGUF supported by the library. Verified files are stored locally.",
            "対応する Qwen の GGUF ファイルを選択します。検証後に端末に保存します。");
    }

    Button ImportButton(WrapPanel row)
    {
        var button=ActionButton(row,ImportTitle(),PickModel);
        button.ToolTip=ImportHelp();
        return button;
    }

    void PickModel()
    {
        var dialog=new OpenFileDialog {
            Title=P("选择模型库支持的 Qwen GGUF 文件","Select a supported Qwen GGUF file","対応する Qwen GGUF ファイルを選択"),
            Filter="Qwen GGUF (*.gguf)|*.gguf",CheckFileExists=true,Multiselect=false,RestoreDirectory=true
        };
        if(dialog.ShowDialog(window)!=true || exiting)return;
        if(welcoming)FinishPlan();
        else if(!setup)Get<StackPanel>("Controls").IsEnabled=false;
        Send(new {op="transfer",action="import",path=dialog.FileName});
    }

    void EndTransfer()
    {
        transfer=null;
        Get<StackPanel>("SetupTransfers").Children.Clear();
        Get<StackPanel>("MainTransfers").Children.Clear();
        Get<StackPanel>("Controls").IsEnabled=lastState!=null && !(bool)lastState["busy"];
    }

    void Transfer(Map data)
    {
        if(Object.Equals(data["phase"],"completed") || Object.Equals(data["phase"],"cancelled")) {
            EndTransfer();
            importedFile=Object.Equals(data["phase"],"completed") && data.ContainsKey("importing") &&
                Object.Equals(data["importing"],true);
            if(importedFile && !setup) {
                var host=Get<StackPanel>("MainTransfers");
                var receipt=Line(host,ImportedMessage());
                var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(8)};
                timer.Tick+=delegate{timer.Stop();host.Children.Remove(receipt);};
                timer.Start();
            }
            if(setup)Progress(P("正在准备…","Getting ready…","準備中…"),-1,false);
            return;
        }
        importedFile=false;
        bool first=Object.Equals(data["initial"],true);
        if(first) {
            if(!setup)SetSetup(true);
            Get<StackPanel>("SetupLegacy").Visibility=Visibility.Collapsed;
            Get<StackPanel>("SetupTransfers").Visibility=Visibility.Visible;
        }
        if(transfer==null || first!=transfer.Initial) {
            EndTransfer();
            transfer=new TransferCard(this,first);
            Get<StackPanel>(first?"SetupTransfers":"MainTransfers").Children.Add(transfer.Card);
            // Only lock model changes. The pad, history and settings stay available.
            Get<StackPanel>("Controls").IsEnabled=false;
            if(!first && !setup && !listening && !Get<TextBox>("Pad").IsKeyboardFocused)
                Get<ScrollViewer>("MainBody").ScrollToTop();
        }
        transfer.Data=data;
        transfer.Refresh();
    }

    // Keep controls alive across progress messages, especially while the source menu is open.
    sealed class TransferCard
    {
        readonly Panel owner;
        internal readonly bool Initial;
        internal readonly Border Card;
        internal Map Data;
        readonly TextBlock title, name, stats, notice, route, sourceLabel, help;
        readonly ProgressBar meter;
        readonly Button pause, resume, retry, import, background, skip, cancel;
        readonly ComboBox menu;
        readonly WrapPanel streams;
        string language;
        bool updating;

        internal TransferCard(Panel owner,bool first)
        {
            this.owner=owner;
            Initial=first;
            var body=new StackPanel();
            Card=new Border {Background=Brush("#F4F9F7"),BorderBrush=Brush("#D2E7DD"),
                BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(16),
                Padding=first?new Thickness(24,16,24,19):new Thickness(18,7,18,9),
                Margin=new Thickness(0,12,0,0),Child=body};
            title=Line(body,"",first?23:16);
            title.FontWeight=FontWeights.SemiBold;
            name=Line(body,"",first?16:14);
            name.Margin=new Thickness(0,0,0,7);
            meter=new ProgressBar{Maximum=100,Height=7,BorderThickness=new Thickness(0),
                Background=Brush("#D8E7E2"),Foreground=Brush("#198662")};
            body.Children.Add(meter);
            stats=Line(body,"",13);
            notice=Line(body,"",14);
            notice.Foreground=Brush("#95431E");
            var actions=new WrapPanel();
            body.Children.Add(actions);
            pause=Command(actions,"pause");
            resume=Command(actions,"resume");
            retry=Command(actions,"retry");
            import=owner.ImportButton(actions);
            streams=new WrapPanel {VerticalAlignment=VerticalAlignment.Center};
            actions.Children.Add(streams);
            sourceLabel=Line(streams,"",13);
            sourceLabel.VerticalAlignment=VerticalAlignment.Center;
            sourceLabel.Margin=new Thickness(5,0,8,0);
            menu=new ComboBox{Width=138,Height=32,FontSize=13,VerticalContentAlignment=VerticalAlignment.Center,
                Margin=new Thickness(0,4,8,4)};
            streams.Children.Add(menu);
            menu.SelectionChanged+=delegate {
                if(updating || menu.SelectedIndex<0)return;
                string value=new[]{"auto","primary","alternate"}[menu.SelectedIndex];
                owner.Send(new {op="transfer",action="source",source=value});
            };
            route=Line(body,"",13);
            route.Foreground=Brush("#586964");
            help=Line(body,"",13);
            var bottom=new WrapPanel();
            if(first)body.Children.Add(bottom);
            background=Command(bottom,"background");
            skip=Command(bottom,"skip");
            cancel=Command(first?bottom:actions,"cancel");
            cancel.Background=Brushes.Transparent;
            cancel.BorderBrush=Brush("#B9CFC6");
            if(first)Primary(background);
        }

        Button Command(WrapPanel row,string action)
        {
            return ActionButton(row,"",delegate {owner.Send(new {op="transfer",action=action});});
        }

        static string Amount(long count)
        {
            if(count>=1000000000)return (count/1e9).ToString("0.00")+" GB";
            if(count>=1000000)return (count/1e6).ToString("0.0")+" MB";
            if(count>=1000)return (count/1e3).ToString("0.0")+" KB";
            return count+" B";
        }

        static string Remaining(long seconds)
        {
            if(seconds<0)return P("正在估算剩余时间","Estimating time left","残り時間を計算中");
            var span=TimeSpan.FromSeconds(Math.Min(seconds,31536000));
            var clock=span.TotalHours>=1 ? (int)span.TotalHours+":"+span.Minutes.ToString("00")
                                         : span.Minutes.ToString("00");
            return P("约剩 ","About ","残り約 ")+clock+":"+span.Seconds.ToString("00")+P(""," left","");
        }

        static string Reason(string code,string text,bool importing)
        {
            if(code=="DISK")return P("磁盘空间不足。请腾出空间后重试。","Free up disk space, then retry.","空き容量を確保して再試行してください。");
            if(code=="WRITE")return P("无法写入文件。请检查目录权限和磁盘空间。","Cannot save the file. Check folder permissions and free space.","保存できません。フォルダーの権限と空き容量を確認してください。");
            if(code=="BUSY")return P("模型正在使用。请稍后重试。","The model is in use. Try again shortly.","モデルを使用中です。しばらくしてから再試行してください。");
            if(code=="EXISTS")return P("已有同名模型，未覆盖。","A model with this name already exists. It was not overwritten.","同名のモデルがあるため上書きしませんでした。");
            if(code=="IMPORT" || importing)return P("导入失败。请选择与模型库版本一致的完整 GGUF 文件。",
                "Import failed. Choose a complete GGUF matching the library version.",
                "読み込めません。ライブラリと同じバージョンの完全な GGUF を選択してください。");
            if(code=="VERIFY" && text.Contains("现有文件"))return P("现有文件校验失败。请先移走损坏的文件，再重试。",
                "An existing file failed verification. Move it out of the way before retrying.",
                "既存ファイルを検証できません。対象ファイルを移動して再試行してください。");
            if(code=="VERIFY")return P("校验未通过。请重新下载文件。","File verification failed. Download the file again.","ファイルの検証に失敗しました。もう一度取得してください。");
            if(code=="DNS")return P("无法解析下载地址。请检查网络或 DNS 设置。","Cannot resolve the download address. Check your network or DNS settings.","アドレスを解決できません。ネットワークと DNS の設定を確認してください。");
            if(code=="TLS")return P("安全连接失败。请检查系统时间和网络设置。","Secure connection failed. Check system time and network settings.","安全な接続に失敗しました。システム時刻とネットワークを確認してください。");
            if(code=="TIMEOUT")return P("连接超时。请检查网络后继续。","Connection timed out. Check your network and resume.","接続がタイムアウトしました。ネットワークを確認して再開してください。");
            if(code=="INTERRUPTED" || code=="CONNECT")return P("连接中断或无法连接。请确认电脑已联网。","Connection lost or unavailable. Check your internet connection.","接続できません。ネットワークを確認してください。");
            if(code=="RANGE")return P("下载源未正确响应续传请求。请重试。","The source could not resume this file. Retry the download.","配信元が再開要求に対応できませんでした。再試行してください。");
            if(code.StartsWith("HTTP "))return P("下载服务器未能提供文件。请稍后重试。","The server could not provide this file. Try again later.","サーバーからファイルを取得できません。後で再試行してください。");
            return String.IsNullOrEmpty(text)?P("请检查网络连接后重试。","Check your connection and retry.","接続を確認して再試行してください。"):L.T(text);
        }

        long Number(string key,long fallback=0)
        {
            return Data.ContainsKey(key) && Data[key]!=null ? Convert.ToInt64(Data[key]) : fallback;
        }

        string Value(string key)
        {
            return Data.ContainsKey(key)?Convert.ToString(Data[key]):"";
        }

        void Localize()
        {
            language=L.Language;
            pause.Content=P("暂停","Pause","一時停止");
            resume.Content=P("继续下载","Resume","再開");
            retry.Content=L.T("重试");
            import.Content=ImportTitle();
            import.ToolTip=ImportHelp();
            sourceLabel.Text=P("下载源","Source","配信元");
            System.Windows.Automation.AutomationProperties.SetName(menu,sourceLabel.Text);
            menu.ItemsSource=new[]{P("自动","Auto","自動"),"Hugging Face","ModelScope"};
            background.Content=P("先用原文，后台继续","Dictate now, download in background","原文入力を始め、取得を続ける");
            skip.Content=P("暂不下载","Skip for now","今はスキップ");
            cancel.Content=Initial?P("返回模型选择","Back to models","モデル選択に戻る"):P("取消任务","Cancel","キャンセル");
        }

        internal void Refresh()
        {
            string phase=Value("phase"),label=Value("label"),mode=Value("mode"),code=Value("code");
            bool failed=phase=="error", waiting=phase=="waiting", paused=phase=="paused";
            bool active=phase=="downloading" || waiting;
            bool importing=Number("importing")!=0;
            bool canUse=Initial && Number("canUse")!=0;
            bool model=Number("hasMirror")!=0 || label.StartsWith("Qwen") || label.Contains("语音识别模型");
            long done=Number("done"),total=Number("total"),speed=Number("speed"),count=Number("retry");
            string origin=Value("source")=="alternate"?"ModelScope":model?"Hugging Face":"GitHub";
            updating=true;
            if(language!=L.Language)Localize();
            menu.SelectedIndex=mode=="alternate"?2:mode=="primary"?1:0;
            updating=false;
            streams.Visibility=Visible(!importing && Number("hasMirror")!=0 && (active || failed || paused));
            pause.Visibility=Visible(active && !importing);
            resume.Visibility=Visible(paused && !importing);
            retry.Visibility=Visible(failed && !importing);
            import.Visibility=Visible((failed || paused) && (model || importing));
            background.Visibility=Visible(canUse && !importing && code!="IMPORT");
            skip.Visibility=Visible(canUse);
            cancel.Visibility=Visible(!canUse);
            title.Text=failed ? P("准备未完成","Setup incomplete","準備が完了していません") :
                paused ? P("下载已暂停","Download paused","取得を一時停止中") :
                waiting ? String.Format(P("{0} 秒后自动重试","Retrying in {0} s","{0} 秒後に再試行"),Number("wait")) :
                phase=="verifying" ? P("正在校验文件","Verifying file","ファイルを検証中") :
                importing ? P("正在导入本地文件","Importing local file","ファイルを読み込み中") :
                active ? (Initial ? P("正在下载","Downloading","ダウンロード中") : P("正在后台下载","Downloading in background","バックグラウンドで取得中")) :
                P("正在准备模型","Preparing model","モデルを準備中");
            title.Foreground=Brush(failed?"#95431E":"#07654F");
            name.Text=L.T(label.Length>0?label:!failed?Value("text"):"");
            name.Visibility=Visible(!String.IsNullOrEmpty(name.Text));
            meter.IsIndeterminate=(total<=0 && !failed && !paused) || (phase=="verifying" && !importing);
            meter.Value=total>0?Math.Min(100,done*100.0/total):0;
            meter.Visibility=Visible(total>0 || meter.IsIndeterminate);
            System.Windows.Automation.AutomationProperties.SetName(meter,title.Text);
            stats.Text=total>0 ? (int)meter.Value+"%    "+Amount(done)+" / "+Amount(total) : done>0?Amount(done):"";
            if(phase=="downloading" && !importing) {
                if(speed>0)stats.Text+="   ·   "+Amount(speed)+"/s";
                stats.Text+=(stats.Text.Length>0?"   ·   ":"")+Remaining(Number("eta",-1));
            }
            stats.Visibility=Visible(stats.Text.Length>0);
            notice.Text=failed?Reason(code,Value("text"),importing):"";
            if(waiting && count>0)notice.Text=String.Format(P("第 {0} 次重试","Retry {0}","再試行 {0} 回目"),count);
            if((failed || waiting) && code.Length>0)notice.Text+="  ["+code+"]";
            notice.Visibility=Visible(notice.Text.Length>0);
            route.Text=P("当前来源  ·  ","Downloading from  ·  ","現在の配信元  ·  ")+origin;
            route.Visibility=Visible(!importing && (active || paused || failed) && label.Length>0);
            help.Text=canUse?P("语音识别已就绪。可以先用原文输入，稍后再用 AI 整理。",
                "Speech is ready. Start with verbatim dictation and add AI editing later.",
                "音声認識は準備完了です。先に原文入力を使い、後から AI 編集を追加できます。"):
                Initial && !importing && active?P("可以最小化窗口。合盖或手动休眠可能中断下载，唤醒后可继续。",
                    "You can minimize this window. If sleep interrupts the download, resume it after waking.",
                    "最小化できます。スリープで中断した場合は復帰後に再開できます。"):"";
            help.Visibility=Visible(help.Text.Length>0);
        }
    }
}
