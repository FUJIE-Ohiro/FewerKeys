using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    NoiseCheck noiseCheck;
    void CancelNoiseCheck() { if(noiseCheck!=null)noiseCheck.Cancel(); }
    void RemoveNoiseCheck() { CancelNoiseCheck();noiseCheck=null; }

    void NoisePreference(StackPanel stack)
    {
        noiseCheck=new NoiseCheck(stack,Send);
        var controls=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        stack.Children.Add(controls);
        var denoise=new CheckBox{Content=P("减弱电源嗡声（实验性）","Reduce electrical hum (experimental)","電源ハム音を軽減（試験機能）"),
            IsChecked=journal.Denoise,Margin=new Thickness(0,4,18,4),FontSize=13,Foreground=Brush("#172C29"),
            VerticalAlignment=VerticalAlignment.Center};
        denoise.Click+=delegate {
            journal.Denoise=denoise.IsChecked==true;
            journal.Preferences();PushWritingOptions();
        };
        controls.Children.Add(denoise);
        var help=PreferenceNote(stack,P("仅过滤稳定的 50 / 60 Hz 嗡声，无法消除人声和键盘声。录音后在本机处理，可能略有延迟或削弱低音。",
            "Filters steady 50 / 60 Hz hum locally after recording. It may add delay or soften bass. Voices and typing remain.",
            "録音後に端末内で 50 / 60 Hz のハム音を軽減します。遅延や低音の減衰が生じる場合があります。話し声や打鍵音は残ります。"));
        help.Visibility=Visibility.Collapsed;
        var details=new Expander{Header=P("适用情况","When to use it","適用条件"),FontSize=13,
            VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#087C66")};
        details.Expanded+=delegate{help.Visibility=Visibility.Visible;};
        details.Collapsed+=delegate{help.Visibility=Visibility.Collapsed;};
        controls.Children.Add(details);
    }

    // The view receives only a level and a classification. It never handles samples.
    sealed class NoiseCheck
    {
        readonly Action<object> send;
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        readonly Stopwatch clock=new Stopwatch();
        readonly string label=P("测一下环境噪音","Check background noise","環境音を測る");
        public readonly Button Toggle;
        public readonly TextBlock Status;
        string ticket;
        bool started;

        public NoiseCheck(StackPanel stack,Action<object> post)
        {
            send=post;
            var row=PreferenceRow(stack,P("麦克风与降噪","Microphone and noise reduction","マイクとノイズ軽減"));
            Toggle=PreferenceButton(row,label,Click);
            var notice=PreferenceNote(stack,P("保持安静 3 秒。录音仅在本机分析，不保存、不上传。",
                "Stay quiet for 3 seconds. Audio is analyzed locally, never saved or uploaded.",
                "3 秒間静かにしてください。音声は端末内で解析し、保存・送信しません。"));
            Toggle.ToolTip=notice.Text;
            System.Windows.Automation.AutomationProperties.SetHelpText(Toggle,notice.Text);
            Status=Line(stack,"",13);
            Status.Margin=new Thickness(0,6,0,0);
            Status.Foreground=Brush("#087C66");
            Status.Visibility=Visibility.Collapsed;
            timer.Tick+=delegate { Tick(clock.ElapsedMilliseconds); };
        }
        void Show(string text,bool warning=false)
        {
            if(Status.Text==text)return;
            Status.Text=text;
            Status.Foreground=Brush(warning?"#A14424":"#087C66");
            Status.Visibility=Visibility.Visible;
        }
        void Click()
        {
            if(ticket!=null){Cancel();return;}
            ticket=Guid.NewGuid().ToString("N");
            Toggle.Content=P("取消测试","Cancel check","測定を中止");
            Show(P("正在打开麦克风…","Opening microphone…","マイクを準備中…"));
            clock.Restart();
            timer.Start();
            send(new {op="noiseCheck",ticket=ticket});
        }
        void Finish(string message,bool warning=false)
        {
            timer.Stop();
            clock.Reset();
            ticket=null;
            started=false;
            Toggle.Content=label;
            Show(message,warning);
        }
        public void Cancel(bool timedOut=false)
        {
            if(ticket==null)return;
            string id=ticket;
            Finish(timedOut?P("测试超时，请检查麦克风后重试。","Check timed out. Check the microphone and try again.",
                "測定がタイムアウトしました。マイクを確認して再度お試しください。"):Advice("cancelled",0),timedOut);
            send(new {op="noiseCancel",ticket=id});
        }
        public void Tick(long elapsed)
        {
            if(ticket==null)return;
            if(elapsed>=10000){Cancel(true);return;}
            if(!started)return;
            long n=3-elapsed/1000;
            Show(n>0?P("请保持安静，还剩 "+n+" 秒","Stay quiet · "+n+" s left","静かにしてください · 残り "+n+" 秒"):
                P("正在分析环境噪音…","Analyzing background noise…","環境音を解析中…"));
        }
        public void Receive(Map data)
        {
            object id,op;
            if(ticket==null || !data.TryGetValue("ticket",out id) || !ticket.Equals(id) || !data.TryGetValue("op",out op))return;
            if((op as string)=="noiseStarted"){
                if(!started){started=true;clock.Restart();Tick(0);}
                return;
            }
            if((op as string)!="noiseResult")return;
            object value;
            string kind=data.TryGetValue("kind",out value)?value as string:null;
            int hz=data.TryGetValue("humHz",out value) && value is int?(int)value:0;
            if(kind=="hum" && hz!=50 && hz!=60)kind="error";
            string prefix="";
            if(kind=="quiet" || kind=="moderate" || kind=="loud" || kind=="hum"){
                if(data.TryGetValue("level",out value) && value is int && (int)value>=-180 && (int)value<=0)
                    prefix=value+" dBFS  ·  ";
                else kind="error";
            }
            Finish(prefix+Advice(kind,hz),kind!="quiet" && kind!="moderate" && kind!="cancelled");
        }
        public static string Advice(string kind,int hz)
        {
            switch(kind){
                case "quiet":return P("环境安静，通常无需降噪。","Quiet. Noise reduction is usually unnecessary.","静かです。通常、ノイズ軽減は不要です。");
                case "moderate":return P("有轻微底噪，试试靠近麦克风说话。","Some background noise. Try moving closer to the microphone.","少し雑音があります。マイクに近づいて話してみてください。");
                case "loud":return P("背景声较大，请远离噪声源，或调低麦克风增益。","Loud background. Move away from noise or lower microphone gain.","周囲の音が大きめです。音源から離れるかマイクのゲインを下げてください。");
                case "hum":return P("可能有 "+hz+" Hz 电源嗡声，可试用下方的降噪选项。","Possible "+hz+" Hz hum. Try the hum filter below.",hz+" Hz のハム音の疑い。下の軽減機能をお試しください。");
                case "silent":return P("未检测到输入，请检查麦克风和静音设置。","No signal. Check your microphone and mute settings.","入力がありません。マイクとミュート設定を確認してください。");
                case "clipping":return P("输入过强，请调低麦克风增益后重测。","Input is clipping. Lower microphone gain and try again.","入力が強すぎます。マイクのゲインを下げて再測定してください。");
                case "unstable":return P("声音变化较大，请暂停说话和打字后重测。","Levels varied. Try again without speaking or typing.","音量の変化が大きいため、話したり入力したりせずに再測定してください。");
                case "busy":return P("麦克风正忙，请稍后再试。","Microphone busy. Try again shortly.","マイクは使用中です。しばらくしてからお試しください。");
                case "cancelled":return P("已取消测试。","Check cancelled.","測定を中止しました。");
                default:return P("测试失败，请检查麦克风连接和访问权限。","Check failed. Check the microphone connection and permissions.","測定できませんでした。マイクの接続とアクセス許可を確認してください。");
            }
        }
    }
}
