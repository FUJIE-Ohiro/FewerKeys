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
    static TextBlock Line(System.Windows.Controls.Panel itemHolder,string content,double font=14)
    {
        var line=new TextBlock{Text=content,FontSize=font,TextWrapping=TextWrapping.Wrap,
            Foreground=Brush("#284842"),Margin=new Thickness(0,4,0,5)};
        if(font>=19) line.FontWeight=FontWeights.SemiBold;
        itemHolder.Children.Add(line);
        return line;
    }
    static Button ActionButton(System.Windows.Controls.Panel holder,string title,Action act)
    {
        var btn=new Button{Content=title,Background=Brush("#E5F4EE"),Foreground=Brush("#07654F"),
            Margin=new Thickness(0,4,6,4),Padding=new Thickness(10,7,10,7)};
        btn.Click+=delegate{act();};holder.Children.Add(btn);return btn;
    }
    bool Ask(string question)
    {
        bool yes=false;
        var stack=new StackPanel {Margin=new Thickness(24)};
        var dialog=new Window{Owner=window.IsVisible?window:null,Title=BrandName,Width=438,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=window.IsVisible?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen,
            Content=stack,ShowInTaskbar=false,Topmost=true};
        Line(stack,question,15);
        var row=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        stack.Children.Add(row);
        ActionButton(row,P("取消","Cancel","キャンセル"),dialog.Close).IsCancel=true;
        ActionButton(row,P("确认","Confirm","確認"),delegate{yes=true;dialog.Close();});
        dialog.ShowDialog();return yes;
    }
    StackPanel Page()
    {
        var scroll=Get<ScrollViewer>("Workspace"); scroll.Visibility=Visibility.Visible;
        scroll.ScrollToTop();
        var body=Get<StackPanel>("WorkspaceBody");
        body.Children.Clear();return body;
    }
    void ClosePage()
    {
        settingsOpen=false;historyOpen=false;welcoming=false;
        Button("Preferences").Content=P("设置","Settings","設定");
        Get<ScrollViewer>("Workspace").Visibility=Visibility.Collapsed;
        Get<StackPanel>("WorkspaceBody").Children.Clear();
        Button("Journal").Content=P("历史记录","History","履歴");
    }
    Action<Map> shortcutFeedback;
    void PickShortcut(string title,Action<string,string> picked,Action<string> error)
    {
        if(listening){error("busy");return;}
        var stack=new StackPanel{Margin=new Thickness(24)};
        var dialog=new Window{Owner=window,Title=title,Width=434,Content=stack,ShowInTaskbar=false,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        string token=Guid.NewGuid().ToString("N");
        var heading=Line(stack,P("正在准备…","Getting ready…","準備中…"),19);
        Line(stack,P("按下想用的键或组合键，再全部松开。比如右 Ctrl、F8 或 Ctrl+Shift+J。",
            "Press your shortcut and release all keys. Try Right Ctrl, F8 or Ctrl+Shift+J.",
            "キーを押し、すべて離してください。例：右 Ctrl、F8、Ctrl+Shift+J。"));
        Line(stack,P("Esc 取消。切换窗口或等待 15 秒也会取消。","Esc, switching windows or waiting 15 seconds cancels.",
            "Esc、ウィンドウの切り替え、または 15 秒の経過でキャンセルします。"),13);
        ActionButton(stack,P("取消","Cancel","キャンセル"),dialog.Close).HorizontalAlignment=HorizontalAlignment.Right;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};
        timer.Tick+=delegate{dialog.Close();};
        shortcutFeedback=delegate(Map answer){
            if((string)answer["ticket"]!=token)return;
            var code=answer["code"] as string;
            var label=answer["label"] as string;
            if(label=="ready"){heading.Text=P("请按快捷键","Press a shortcut","キーを押してください");return;}
            if(code!=null)picked(code,L.T(label));
            else if(label!="cancel")error(label);
            dialog.Close();
        };
        dialog.ContentRendered+=delegate {
            timer.Start();
            Send(new {op="shortcutPick",ticket=token,hwnd=new WindowInteropHelper(dialog).Handle.ToInt64()});
        };
        dialog.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
            e.Handled=true;
            if(e.Key==System.Windows.Input.Key.Escape)dialog.Close();
        };
        bool closing=false;
        dialog.Closing+=delegate{closing=true;};
        dialog.Deactivated+=delegate{if(!closing && dialog.IsVisible)dialog.Close();};
        try{dialog.ShowDialog();}
        finally{
            timer.Stop();
            shortcutFeedback=null;
            Send(new {op="shortcutCancel"});
        }
    }
    void ShortcutSettings(StackPanel stack)
    {
        Line(stack,P("听写快捷键","Dictation shortcuts","音声入力キー"),19);
        // Older clients without editable bindings still show their actual keys.
        if(!lastState.ContainsKey("editBinding")) {
            Line(stack,Label("EditKey").Text+"  "+Label("EditLabel").Text+"      "+Label("RawKey").Text+
                P("  原文输入      Esc  取消录音","  Original      Esc  Cancel","  原文入力      Esc  キャンセル"));
            return;
        }
        var row=new WrapPanel();stack.Children.Add(row);
        var msg=Line(stack,"",13);
        Action<string> error=delegate(string reason){
            msg.Foreground=Brush("#A14424");
            msg.Visibility=Visibility.Visible;
            if(reason=="typing")msg.Text=P("为避免影响打字，请加上 Ctrl、Alt 或 Win。",
                "Include Ctrl, Alt or Win to avoid interrupting typing.","文字入力との重複を避けるため、Ctrl、Alt または Win を追加してください。");
            else if(reason=="altgr")msg.Text=P("请用左 Alt 录入 Ctrl+Alt 组合，避免与 AltGr 打字冲突。",
                "Use Left Alt with Ctrl to avoid an AltGr typing conflict.","AltGr 入力と重なるため、Ctrl と左 Alt をお使いください。");
            else if(reason=="reserved")msg.Text=P("这个键用于系统操作或常用编辑功能，请换一组。",
                "This shortcut is reserved for the system or editing. Try another.","システムや編集操作用のキーです。他のキーをお試しください。");
            else if(reason=="busy")msg.Text=P("请先结束录音或完成服务设置。","Finish recording or service setup first.","録音またはサービス設定を完了してください。");
            else msg.Text=P("暂不支持这个键，请尝试其他快捷键。","Unsupported key. Try another shortcut.","このキーは使用できません。他のキーをお試しください。");
        };
        Action changed=null;
        Func<string,string,string,Button> picker=(title,binding,key)=>{
            var group=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(group);
            Line(group,title).VerticalAlignment=VerticalAlignment.Center;
            Button cap=null;
            cap=ActionButton(group,L.T((string)lastState[key]),delegate{
                PickShortcut(title,delegate(string code,string label){
                    cap.Tag=code;cap.Content=label;changed();
                },error);
            });
            cap.Tag=lastState[binding];cap.MinWidth=105;
            cap.Margin=new Thickness(8,4,16,4);
            cap.Background=Brush("#F8FCFA");cap.BorderBrush=Brush("#B3CFC5");
            cap.ToolTip=P("点击并按新快捷键","Click and press a new shortcut","クリックして新しいキーを押す");
            System.Windows.Automation.AutomationProperties.SetName(cap,title);
            return cap;
        };
        var edit=picker(P("智能整理","AI edit","AI 整理"),"editBinding","editKey");
        var raw=picker(P("原文输入","Original","原文入力"),"rawBinding","rawKey");
        Action<string,string> submit=(first,second)=>{
            row.IsEnabled=false;
            Send(new {op="shortcuts",edit=first,raw=second});
        };
        var apply=ActionButton(row,P("应用","Apply","適用"),
            delegate{submit((string)edit.Tag,(string)raw.Tag);});
        ActionButton(row,P("恢复默认","Reset","既定に戻す"),delegate{submit("alt_right","ctrl_right");});
        changed=delegate{
            bool duplicate=Object.Equals(edit.Tag,raw.Tag);
            apply.IsEnabled=!duplicate &&
                (!Object.Equals(edit.Tag,lastState["editBinding"]) || !Object.Equals(raw.Tag,lastState["rawBinding"]));
            msg.Foreground=Brush("#A14424");
            msg.Text=duplicate?P("请为两种操作选择不同的键。","Choose two different keys.","別々のキーを選択してください。"):"";
            msg.Visibility=Visible(duplicate);
        };
        changed();
        if(lastState.ContainsKey("shortcutResult")) {
            string result=(string)lastState["shortcutResult"];
            lastState.Remove("shortcutResult");
            msg.Visibility=Visibility.Visible;
            if(result=="saved"){
                msg.Foreground=Brush("#07654F");
                msg.Text=P("快捷键已保存并生效。","Shortcuts saved and active.","キーを保存し、適用しました。");
            } else if(result=="busy")msg.Text=P("请先结束录音或完成服务设置。","Finish recording or service setup first.","録音またはサービス設定を完了してください。");
            else if(result=="temporary")msg.Text=P("保存失败，新快捷键仅本次有效。","Could not save. New shortcuts apply to this session only.","保存失敗。今回は新しいキーを使用します。");
            else msg.Text=P("快捷键已被占用或不可用，仍使用原设置。","A key is in use or unavailable. Previous shortcuts retained.","キーが使用中か無効です。元の設定を維持します。");
        }
        Line(stack,P("点击键帽，按新快捷键，松开后点“应用”。再按一次结束录音，Esc 取消。请避开其他软件的常用快捷键。",
            "Click a key, press and release the new shortcut, then apply. Repeat to stop recording. Esc cancels. Avoid shortcuts used by other apps.",
            "キーをクリックし、新しいキーを押して離し、適用します。再度押すと録音終了、Esc でキャンセル。他のアプリと重なるキーは避けてください。"),13);
    }
    void SettingsPage()
    {
        if(welcoming || setup || journal==null || lastState==null)return;
        ClosePage();settingsOpen=true;
        var stack=Page();
        Button("Preferences").Content=P("返回听写","Back","戻る");
        Line(stack,P("设置","Settings","設定"),24);
        var row=new WrapPanel{Margin=new Thickness(0,9,0,9)};stack.Children.Add(row);
        Line(row,P("界面语言   ","Language   ","表示言語   ")).VerticalAlignment=VerticalAlignment.Center;
        var source=Get<ComboBox>("Locale");
        var language=new ComboBox{ItemsSource=source.ItemsSource,SelectedIndex=source.SelectedIndex,
            Width=140,Height=32,VerticalContentAlignment=VerticalAlignment.Center};
        row.Children.Add(language);
        language.SelectionChanged+=delegate { if(language.SelectedIndex>=0)source.SelectedIndex=language.SelectedIndex; };
        ShortcutSettings(stack);
        var modes=new WrapPanel{Margin=new Thickness(0,13,0,3)};
        stack.Children.Add(modes);
        Line(modes,P("输入方式","Input method","入力方法")).FontWeight=FontWeights.SemiBold;
        var paste=new RadioButton{Content=P("优先粘贴","Prefer paste","貼り付け優先"),
            GroupName="inputMethod",IsChecked=journal.PasteAll && !journal.PasteOnly,Margin=new Thickness(18,5,0,0)};
        var strict=new RadioButton{Content=P("仅整段粘贴","Paste only","一括貼り付けのみ"),
            GroupName="inputMethod",IsChecked=journal.PasteOnly,Margin=paste.Margin};
        var type=new RadioButton{Content=P("逐字输入","Type character by character","一文字ずつ入力"),
            GroupName="inputMethod",IsChecked=!journal.PasteAll,Margin=paste.Margin};
        modes.Children.Add(paste);modes.Children.Add(strict);modes.Children.Add(type);
        RoutedEventHandler change=delegate(object sender,RoutedEventArgs args) {
            journal.PasteAll=sender!=type;
            journal.PasteOnly=sender==strict;
            journal.Preferences();
            Send(new {op="delivery",paste=journal.PasteAll});
        };
        paste.Checked+=change;strict.Checked+=change;type.Checked+=change;
        Line(stack,P("漏字、重复或标点异常时，试试整段粘贴。无法粘贴或没有文字出现时，换成逐字输入。",
            "Missing or repeated text? Try pasting as a block. If paste is blocked or nothing appears, switch to typing.",
            "文字の抜けや重複、句読点の乱れには一括貼り付けを。貼り付けできない場合は一文字ずつ入力してください。"),13);
        Line(stack,P("粘贴会临时使用剪贴板。选“优先粘贴”时，遇到图片、文件或富文本会保留剪贴板，核对输入框后尝试逐字输入。",
            "Paste uses the clipboard briefly. Prefer paste keeps images, files and rich text intact and tries typing in the original verified field.",
            "貼り付け時はクリップボードを一時使用します。貼り付け優先では画像・ファイル・書式付き文字を保持し、元の入力欄を確認できた場合に文字入力を試みます。"),13);
        var loadTip=new CheckBox { Content=P("模型加载较慢时显示说明","Explain slower model loading","モデルの読み込みに時間がかかるときに説明を表示"),
            IsChecked=!journal.HideLoadTip,Margin=new Thickness(0,12,0,4) };
        var edgeTip=new CheckBox { Content=P("提醒我检查可能没录全的开头或结尾","Warn about possibly cut-off speech","録音の冒頭や末尾が欠けた可能性を通知"),
            IsChecked=!journal.HideEdgeTip,Margin=new Thickness(0,6,0,4) };
        loadTip.Click+=delegate { SaveTipChoice(false,loadTip.IsChecked!=true); };
        edgeTip.Click+=delegate { SaveTipChoice(true,edgeTip.IsChecked!=true); };
        loadToggle=loadTip;edgeToggle=edgeTip;
        stack.Children.Add(loadTip);stack.Children.Add(edgeTip);
        InputDiagnostics(stack);
        Line(stack,P("历史与隐私","History and privacy","履歴とプライバシー"),19).Margin=new Thickness(0,16,0,6);
        Line(stack,P("最多 20 条 · 只在本机加密保存文字 · 不存录音","Last 20 · encrypted locally · no audio saved","最新20件 · 端末内でテキストを暗号化 · 録音は保存しません"),13);
        var options=new WrapPanel();stack.Children.Add(options);
        Line(options,P("自动清除  ","Delete after  ","自動削除  ")).VerticalAlignment=VerticalAlignment.Center;
        var list=new ComboBox{ItemsSource=new[]{P("不记录","Off","保存しない"),P("退出时","On exit","終了時"),
            P("1 小时","1 hour","1時間"),P("24 小时","24 hours","24時間"),P("7 天","7 days","7日"),P("30 天","30 days","30日"),
            P("仅限条数","Count only","件数のみ")},SelectedIndex=Array.IndexOf(Journal.Options,journal.Hours),
            Margin=new Thickness(0,3,12,3),Width=135,VerticalContentAlignment=VerticalAlignment.Center};
        options.Children.Add(list);
        list.SelectionChanged+=delegate {
            if(list.SelectedIndex<0)return;
            int next=Journal.Options[list.SelectedIndex];
            if((next==0 || next==-1 || next>0) && journal.Items.Any(i=>next<=0 || i.At<=DateTime.UtcNow.AddHours(-next).Ticks)
                && !Ask(P("将清除超过期限的本地记录，继续吗？","Remove history outside the new limit?","期限外の履歴を削除しますか？"))) {SettingsPage();return;}
            journal.Hours=next;journal.Preferences();journal.Save();
            if(next==0) {ticket=null;editing=null;ForgetCurrent();}
            Expire();SettingsPage();
        };
        var more=new WrapPanel{Margin=new Thickness(0,16,0,0)};stack.Children.Add(more);
        ActionButton(more,P("模型与服务","Models and services","モデルとサービス"),delegate{
            ClosePage();var pane=Get<Expander>("ModelPane");pane.IsExpanded=true;pane.BringIntoView();
        });
    }
    void History()
    {
        if(welcoming || setup || journal==null || lastState==null)return;
        ClosePage();historyOpen=true;
        var stack=Page();
        Button("Journal").Content=P("返回听写","Back","戻る");
        Line(stack,P("听写历史","History","入力履歴"),24);
        Line(stack,P("最多 20 条 · 只在本机加密保存文字 · 不存录音","Last 20 · encrypted locally · no audio saved","最新20件 · 端末内でテキストを暗号化 · 録音は保存しません"));
        var options=new WrapPanel();stack.Children.Add(options);
        ActionButton(options,P("保留期限","Retention","保存期間"),SettingsPage);
        ActionButton(options,P("清空历史","Clear history","すべて削除"),delegate{
            if(!Ask(P("删除全部本地听写记录？试写框文字保留。","Delete all history? The pad stays intact.","全履歴を削除しますか？入力欄は残ります。")))return;
            ticket=null;editing=null;ForgetCurrent();journal.Items.Clear();journal.Save();History();
        });
        Line(stack,P("点击浮窗的回箭头恢复原文。位置无法核对时，点击文档图标复制原文。",
            "Click Undo in the toolbar to restore. If unavailable, use the document icon to copy the original.",
            "ツールバーの戻る矢印で原文を復元。復元できない場合は書類アイコンで原文をコピーできます。"),13);
        if(journal.Failed) Line(stack,P("本地记录读写失败，请检查空间和权限。","History storage error. Check permissions and space.","履歴の読み書きに失敗しました。"));
        if(journal.Items.Count==0)Line(stack,P("暂无历史","No entries yet","履歴はありません"),18);
        foreach(var item in journal.Items) {
            var card=new StackPanel();
            stack.Children.Add(new Border{CornerRadius=new CornerRadius(12),Background=Brush("#F1F7F5"),
                Padding=new Thickness(16,9,16,9),Margin=new Thickness(0,10,0,0),Child=card});
            Line(card,new DateTime(item.At,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd  HH:mm")+
                (item.Pending?P("   ·   未自动输入","   ·   Not inserted","   ·   未入力"):""),12);
            Line(card,item.Text,16);
            if(item.Raw!=item.Text)Line(card,P("原文  ","Original  ","原文  ")+item.Raw,13);
            var row=new WrapPanel();card.Children.Add(row);
            var copied=Line(card,"",12);copied.Visibility=Visibility.Collapsed;
            ActionButton(row,P("复制结果","Copy","コピー"),delegate{CopyText(item.Text,"结果");copied.Text=Label("VoiceStatus").Text;copied.Visibility=Visibility.Visible;});
            ActionButton(row,P("复制原文","Copy original","原文コピー"),delegate{CopyText(item.Raw,"原文");copied.Text=Label("VoiceStatus").Text;copied.Visibility=Visibility.Visible;});
            ActionButton(row,P("重新整理","Rewrite","再整理"),delegate{Rewrite(item);});
            ActionButton(row,P("删除","Delete","削除"),delegate{
                if(item==current)ForgetCurrent();
                if(item==editing){ticket=null;editing=null;}
                journal.Items.Remove(item);journal.Save();History();
            });
        }
    }
    void Welcome(Map data)
    {
        welcomeData=data;welcoming=true;
        Button("Preferences").Visibility=Button("Journal").Visibility=Button("ExitApp").Visibility=Visibility.Collapsed;
        Get<ComboBox>("Locale").Visibility=Visibility.Collapsed;
        var stack=Page();
        Line(stack,"FewerKeys",32).Margin=new Thickness(0,60,0,18);
        Line(stack,"选择界面语言    /    Choose language    /    言語を選択",18);
        foreach(string key in new[]{"zh","en","ja"}) {
            var b=ActionButton(stack,key=="zh"?"简体中文":key=="ja"?"日本語":"English",delegate{
                ChangeLanguage(key);});
            b.FontSize=17;b.Height=52;
        }
    }
    void Plans(Map data)
    {
        Get<ComboBox>("Locale").Visibility=Visibility.Visible;
        var stack=Page();
        if(data.ContainsKey("plans") && RenderPlans(stack,data,true))return;
        Line(stack,P("欢迎使用随口写","Welcome to FewerKeys","こえうちへようこそ"),25);
        var hw=(Map)data["hardware"];
        var installed=(Map)data["installed"];
        var amounts=(Map)data["downloads"];
        Func<string,bool> available=key=>((installed.ContainsKey(key)&&(bool)installed[key])||amounts.ContainsKey(key)) && (bool)hw["cuda"];
        bool can=available("4b");
        bool smart=(string)((Map)data["advice"])["suitable"]=="4b" && can;
        Line(stack,L.T((string)hw["gpu"])+"   ·   "+Memory(hw["ram_gib"])+P(" 内存"," RAM"," メモリ")+
            (hw["vram_gib"]==null?"":"   ·   "+Memory(hw["vram_gib"])+" VRAM"));
        var speech=(Map)data["speech"];
        var voice=(Map)speech["installed"];
        Func<string,string,string> cost=delegate(string s,string e){
            double n=(bool)voice[s]?0:(s=="0.6b"?0.850:2.185);
            if(!(bool)data["cached"])n+=0.018;
            if(amounts.ContainsKey(e)) {
                var token=System.Text.RegularExpressions.Regex.Match((string)amounts[e],@"\d+(\.\d+)?");
                if(token.Success)n+=Double.Parse(token.Value,System.Globalization.CultureInfo.InvariantCulture);
            }
            return n<=0?P("已安装","Installed","インストール済み"):"≈ "+n.ToString("0.00")+" GB";
        };
        var choices=new RadioButton[4];
        var titles=new[]{P("轻量模式","Light","軽量"),P("智能模式","Smart","スマート"),P("云端模式","Cloud","クラウド"),P("自定义模式","Custom","カスタム")};
        var details=new[]{P("本地转写 · 普通电脑也可使用","Local dictation, CPU supported","ローカル文字起こし · CPU 対応"),
            can?P("本地识别 + 4B 整理","Local speech + 4B editing","ローカル認識 + 4B 整理"):P("需要 NVIDIA 和 CUDA","NVIDIA CUDA required","NVIDIA CUDA が必要"),
            P("本地转写，下一步配置 API，确认后才发送文字","Local speech. Configure and confirm API before sending text.","端末で認識。API の設定と確認後のみテキストを送信"),
            P("分别选择语音和文字模型","Choose speech and editing models","音声・編集モデルを選択")};
        for(int i=0;i<4;i++) {
            var card=new StackPanel{Margin=new Thickness(9,0,0,0)};
            var row=new RadioButton{Content=card,GroupName="plans",VerticalContentAlignment=VerticalAlignment.Center,
                IsEnabled=i!=1||can,IsChecked=i==(smart?1:0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var border=new Border{Background=Brush("#F2F7F5"),Padding=new Thickness(18,7,8,7),
                Margin=new Thickness(0,6,0,0),Child=row,CornerRadius=new CornerRadius(12)};
            row.Checked+=delegate{border.Background=Brush("#DEF3EA");};
            row.Unchecked+=delegate{border.Background=Brush("#F2F7F5");};
            if(row.IsChecked==true)border.Background=Brush("#DEF3EA");
            stack.Children.Add(border);
            Line(card,titles[i]+(i==(smart?1:0)?P("  ·  推荐","  ·  Recommended","  ·  おすすめ"):"")+
                (i==3 || !row.IsEnabled?"":"    "+cost("0.6b",i==1?"4b":"raw")),16).FontWeight=FontWeights.SemiBold;
            Line(card,details[i],13);
            choices[i]=row;
        }
        var custom=new WrapPanel{Visibility=Visibility.Collapsed};stack.Children.Add(custom);
        var rec=new ComboBox{ItemsSource=new[]{"Qwen3-ASR 0.6B","Qwen3-ASR 1.7B"},SelectedIndex=0,Width=195,Height=32,Margin=new Thickness(0,6,12,4)};
        var names=new[]{"raw","4b","7b","14b"}.Where(k=>k=="raw"||available(k)).ToArray();
        var labels=names.Select(k=>k=="raw"?P("仅转写","Raw","文字起こし"):k=="7b"?"Qwen2.5 7B":"Qwen3 "+k.ToUpperInvariant()).ToArray();
        var edit=new ComboBox{ItemsSource=labels,SelectedIndex=0,Width=170,Height=32,Margin=rec.Margin};
        custom.Children.Add(rec);custom.Children.Add(edit);
        var total=Line(custom,cost("0.6b","raw"));
        SelectionChangedEventHandler updateTotal=delegate{total.Text=cost(rec.SelectedIndex==0?"0.6b":"1.7b",names[edit.SelectedIndex]);};
        rec.SelectionChanged+=updateTotal; edit.SelectionChanged+=updateTotal;
        choices[3].Checked+=delegate{custom.Visibility=Visibility.Visible;};
        choices[3].Unchecked+=delegate{custom.Visibility=Visibility.Collapsed;};
        Line(stack,P("从 GitHub 和 Hugging Face 下载。最近 20 条文字在本机加密保留 24 小时，可在历史记录中更改。",
            "Downloads from GitHub and Hugging Face. History keeps up to 20 texts encrypted locally for 24 hours. Change in History.",
            "GitHub と Hugging Face から取得。履歴は最大20件を端末内に暗号化して24時間保存。履歴で変更できます。"),13);
        var actions=new WrapPanel();stack.Children.Add(actions);
        ActionButton(actions,P("上一步","Back","戻る"),delegate{Welcome(data);});
        var start=ActionButton(actions,P("下载并开始使用","Download and start","ダウンロードして開始"),delegate{
            string s=choices[3].IsChecked==true && rec.SelectedIndex==1?"1.7b":"0.6b";
            string e=choices[3].IsChecked==true?names[edit.SelectedIndex]:choices[2].IsChecked==true?"api":choices[1].IsChecked==true?"4b":"raw";
            FinishPlan(); Send(new {op="plan",speech=s,editor=e});
        });
        start.Background=Brush("#07654F");start.Foreground=Brushes.White;
        start.FontWeight=FontWeights.SemiBold; start.Padding=new Thickness(20,11,20,11);
        if((bool)data["cached"])ActionButton(actions,P("沿用已安装模型","Use installed models","既存モデルを使う"),delegate{FinishPlan();Send(new{op="plan",keep=true});});
    }
    void FinishPlan()
    {
        ClosePage();
        Progress(P("正在准备…","Getting ready…","準備中…"),-1,false);
    }
}
