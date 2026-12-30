using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

internal sealed partial class Panel
{
    bool learningBarBound;

    // The home view uses previously allowed paths only. Running processes are
    // enumerated solely while the user is choosing applications.
    void RefreshLearningBar()
    {
        if(learning==null)return;
        var overview=Button("LearningOverview");
        var select=Button("LearningSelect");
        if(!learningBarBound){
            overview.Click+=delegate{LearningPage();};
            select.Click+=delegate{if(LearningActive)LearningApps();else LearningPage();};
            learningBarBound=true;
        }
        Get<DockPanel>("LearningBar").Visibility=Visibility.Visible;
        overview.Content=P("个性化学习","Personalization","パーソナライズ");
        overview.ToolTip=P("管理学习、提示词与规则","Manage learning, prompts and rules","学習・プロンプト・ルールを管理");
        string summary;
        if(learning.Failed)summary=P("已暂停，请检查本机存储","Paused. Check local storage.","保存先を確認してください");
        else if(!LearningActive)summary=P("已关闭","Off","オフ");
        else if(learning.Apps.Count==0)summary=P("已开启 · 仅试写框","On · Pad only","オン · 試し入力欄のみ");
        else {
            var names=learning.Apps.Select(LearningAppName).Take(3);
            summary=P("已开启 · ","On · ","オン · ")+String.Join("  ·  ",names)+
                (learning.Apps.Count>3?"  +"+(learning.Apps.Count-3):"");
        }
        if(LearningActive)overview.ToolTip=summary;
        select.Content=learning.Failed?P("查看设置","View settings","設定を確認"):
            LearningActive?P("＋ 选择应用","＋ Choose apps","＋ アプリを選択"):P("了解并开启","Set up learning","学習を設定");
    }

    static string LearningAppName(string path)
    {
        if(path=="@pad")return P("内置试写框","Built-in pad","試し入力欄");
        var stem=Path.GetFileNameWithoutExtension(path);
        switch(stem.ToLowerInvariant()){
            case "wechat": case "weixin": return P("微信","WeChat","WeChat");
            case "msedge": return "Microsoft Edge";
            case "chrome": return "Google Chrome";
            case "firefox": return "Firefox";
            case "brave": return "Brave";
            case "notepad": return P("记事本","Notepad","メモ帳");
            case "winword": return "Microsoft Word";
            case "excel": return "Microsoft Excel";
            case "powerpnt": return "Microsoft PowerPoint";
            case "code": return "Visual Studio Code";
            case "codex": return "Codex";
            case "chatgpt": return path.IndexOf(@"\OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)>=0?"Codex":"ChatGPT";
            case "wxwork":return P("企业微信","WeCom","WeCom");
            case "feishu":return P("飞书","Feishu","Feishu");
            default:return stem;
        }
    }

    static bool SelectableEditor(string path)
    {
        try {
            return !CorrectionWatch.Blocked(path) && new DriveInfo(path).DriveType==DriveType.Fixed &&
                File.Exists(path);
        }catch{return false;}
    }

    sealed class AppChoice
    {
        public string Path,Name;
        public CheckBox Check;
        public Image Icon;
        public TextBlock Fallback,Detail;

        public BitmapSource ReadIcon()
        {
            try {
                using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(Path)){
                    if(icon!=null){
                        var bitmap=System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(22,22));
                        bitmap.Freeze();return bitmap;
                    }
                }
            }catch{ /* Ignore unavailable icons. */ }
            return null;
        }
    }

    // Keep the picker responsive even if Windows is slow to extract icons.
    void LoadEditorIcons(IEnumerable<AppChoice> pending,StackPanel page,DockPanel controls,
                         System.Threading.CancellationToken token)
    {
        var requests=pending.Where(c=>c.Icon.Source==null).ToArray();
        Task.Run(delegate{
            foreach(var app in requests){
                if(token.IsCancellationRequested || window.Dispatcher.HasShutdownStarted)return;
                var bitmap=app.ReadIcon();
                if(bitmap==null)continue;
                window.Dispatcher.BeginInvoke(new Action(delegate{
                    if(token.IsCancellationRequested || !page.Children.Contains(controls))return;
                    app.Icon.Source=bitmap;app.Fallback.Visibility=Visibility.Collapsed;
                }));
            }
        });
    }

    void LearningApps()
    {
        if(learning==null || setup || welcoming)return;
        if(learning.Failed){LearningPage();return;}
        var page=LearningHeader(P("选择应用与风格","Apps and styles","アプリと文体"),LearningPage);
        if(LearningActive)EditorPicker(page);
        else Line(page,P("已暂停学习。开启后可选择更多应用。","Learning is paused. Turn it on to add apps.","学習はオフです。オンにするとアプリを追加できます。"));
        var allowed=LearningCard(page);
        var title=Line(allowed,P("已授权应用","Allowed apps","許可済みのアプリ"),16);
        title.FontWeight=FontWeights.SemiBold;title.Foreground=Brush("#172C29");
        PersonalNote(allowed,P("风格仅用于本地 AI 整理。撤销授权将删除该应用的学习记录。","Styles apply to local AI editing. Revoking access removes the app’s learning data.",
            "文体は端末内の AI 整理用です。許可を取り消すと、そのアプリの学習データも削除されます。"));
        foreach(string path in new[]{"@pad"}.Concat(learning.Apps).ToArray())EditorPreferences(allowed,path);
    }

    void EditorPreferences(StackPanel page,string path)
    {
        bool pad=path=="@pad";
        var row=new DockPanel{Margin=new Thickness(0,3,0,3),LastChildFill=true};
        page.Children.Add(row);
        if(!pad){
            var revoke=ActionButton(row,P("撤销","Revoke","取り消す"),delegate{
                if(!Ask(P("撤销此应用的学习授权？将删除来自它的候选、规则（包括共享词条）、整理风格及分应用统计。未提交的新选择会丢弃。",
                    "Revoke access? Candidates, rules including shared words, style and counts for this app will be deleted. Pending selections will be discarded.",
                    "許可を取り消しますか？このアプリの候補・共通語を含むルール・文体・個別集計を削除します。未確定の選択も解除されます。")+"\n\n"+path))return;
                StopLearningWatch(true);learning.Apps.Remove(path);
                learning.Rules.RemoveAll(r=>String.Equals(r.App,path,StringComparison.OrdinalIgnoreCase));
                SaveLearningPage(LearningApps);
            });
            revoke.Foreground=Brush("#99421E");revoke.Background=Brush("#FFFFFF");revoke.Padding=new Thickness(9,5,9,5);
            revoke.Margin=new Thickness(12,3,0,3);
            DockPanel.SetDock(revoke,Dock.Right);
        }
        string[] keys={"default","concise","faithful","formal"};
        var styles=new ComboBox{ItemsSource=new[]{P("默认","Default","既定"),P("精简","Concise","簡潔"),
            P("贴近原话","Faithful","原文に忠実"),P("正式","Formal","フォーマル")},
            SelectedIndex=Math.Max(0,Array.IndexOf(keys,learning.StyleFor(path))),IsEnabled=LearningActive,
            Width=128,Height=31,VerticalContentAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
        if(!LearningActive)styles.Visibility=Visibility.Collapsed;
        AutomationProperties.SetName(styles,LearningAppName(path)+P(" 整理风格"," style"," の文体"));
        styles.SelectionChanged+=delegate{
            if(styles.SelectedIndex<0 || !LearningActive)return;
            StopLearningWatch(true);
            if(!learning.SetStyle(path,keys[styles.SelectedIndex])){LearningPage();return;}
            PersonalNotice();
        };
        row.Children.Add(styles);DockPanel.SetDock(styles,Dock.Right);
        var detail=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(detail);
        var name=Line(detail,LearningAppName(path),14);
        name.Foreground=Brush("#172C29");name.FontWeight=FontWeights.SemiBold;
        name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
        if(!pad) {
            var exe=Line(detail,path,12);
            exe.TextWrapping=TextWrapping.NoWrap;exe.TextTrimming=TextTrimming.CharacterEllipsis;
            exe.ToolTip=path;exe.Margin=new Thickness(0,-2,0,3);exe.Foreground=Brush("#667975");
        }
    }

    static CheckBox EditorChoice(AppChoice item)
    {
        var content=new DockPanel{VerticalAlignment=VerticalAlignment.Center};
        var icon=new Grid{Width=22,Height=22,Margin=new Thickness(8,0,12,0),VerticalAlignment=VerticalAlignment.Center};
        item.Fallback=new TextBlock{Text="\uECAA",FontSize=20,FontFamily=new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),Foreground=Brush("#397C68")};
        item.Icon=new Image();
        icon.Children.Add(item.Fallback);icon.Children.Add(item.Icon);content.Children.Add(icon);
        var words=new Grid();content.Children.Add(words);
        words.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        words.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var name=Line(words,item.Name,14);name.Margin=new Thickness(0,0,10,0);
        name.FontWeight=FontWeights.SemiBold;name.VerticalAlignment=VerticalAlignment.Center;
        var path=Line(words,Path.GetFileName(item.Path),12);item.Detail=path;
        path.VerticalAlignment=VerticalAlignment.Center;path.HorizontalAlignment=HorizontalAlignment.Right;
        Grid.SetColumn(path,1);path.Margin=new Thickness(0);
        path.Foreground=Brush("#667975");
        foreach(var text in new[]{name,path}){
            text.TextWrapping=TextWrapping.NoWrap;text.TextTrimming=TextTrimming.CharacterEllipsis;
        }
        var choice=new CheckBox{Content=content,Margin=new Thickness(8,7,8,7),
            VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            ToolTip=item.Path,Cursor=System.Windows.Input.Cursors.Hand};
        AutomationProperties.SetName(choice,item.Name+"  "+item.Path);
        return choice;
    }

    void EditorPicker(StackPanel page)
    {
        var title=Line(page,P("勾选应用，可一次选择多个","Select one or more apps","アプリを選択（複数可）"),16);
        title.FontWeight=FontWeights.SemiBold;title.Foreground=Brush("#172C29");
        PersonalNote(page,P("本地听写后最多 20 秒内，只核对刚写入的片段。授权按完整路径生效，检测到密码框或无法核实范围时跳过。",
            "Only the new text is checked for up to 20 seconds after local dictation. Access follows the full app path. Password fields and unverified ranges are skipped.",
            "音声入力後20秒以内、入力直後の部分だけを確認します。パス単位で許可し、パスワード欄や範囲が不明な入力は除きます。"));
        PersonalNote(page,P("允许浏览器时，授权范围包括其中所有网站。","Browser access covers all sites in that browser.",
            "ブラウザを許可すると、すべてのサイトが対象になります。")).Foreground=Brush("#8F5516");
        var controls=new DockPanel{Margin=new Thickness(0,5,0,5)};
        page.Children.Add(controls);
        var search=new TextBox{Style=(Style)window.FindResource("Field"),MinHeight=34,Padding=new Thickness(8,4,8,4)};
        var hint=new TextBlock{Text=P("搜索已打开的应用","Search open apps","起動中のアプリを検索"),IsHitTestVisible=false,
            Margin=new Thickness(12,0,8,0),VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#627570")};
        AutomationProperties.SetName(search,hint.Text);
        var header=new Grid{Margin=new Thickness(0,0,8,0)};
        header.Children.Add(search);header.Children.Add(hint);
        var choices=new List<AppChoice>();
        var list=new StackPanel();
        var scroll=new ScrollViewer{Content=list,MaxHeight=184,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var notice=Line(list,"",13);
        page.Children.Add(new Border{Child=scroll,Background=Brush("#FFFFFF"),BorderBrush=Brush("#E7ECEB"),BorderThickness=new Thickness(1),
            Padding=new Thickness(5,2,5,2),CornerRadius=new CornerRadius(9)});
        var error=Line(page,"",13);
        error.Foreground=Brush("#A14424");error.Visibility=Visibility.Collapsed;
        var actions=new DockPanel{Margin=new Thickness(0,6,0,0)};page.Children.Add(actions);
        Func<AppChoice[]> pending=()=>choices.Where(x=>x.Check.IsChecked==true).ToArray();
        var allow=ActionButton(actions,"",delegate{
            if(!LearningActive)return;
            var selected=pending();
            if(selected.Length==0)return;
            // Validate the complete selection before adding any access.
            var stale=selected.Where(x=>!SelectableEditor(x.Path) || learning.Apps.Contains(x.Path,StringComparer.OrdinalIgnoreCase)).ToArray();
            if(stale.Length>0){
                foreach(var item in stale){item.Check.IsChecked=false;item.Check.Tag=null;}
                error.Text=P("应用已变更或已不可用。请刷新列表后重新选择。","An app changed or is unavailable. Refresh and try again.",
                    "アプリが変更されたか利用できません。更新して選び直してください。");
                error.Visibility=Visibility.Visible;return;
            }
            StopLearningWatch(true);
            learning.Apps.AddRange(selected.Select(x=>x.Path));
            learning.Save();PersonalNotice();
            if(learning.Failed){LearningPage();return;}
            ClosePage();
        });
        PersonalPrimary(allow);
        allow.Margin=new Thickness(8,2,0,2);DockPanel.SetDock(allow,Dock.Right);
        var cancel=ActionButton(actions,P("取消","Cancel","キャンセル"),ClosePage);
        cancel.Background=Brush("#FFFFFF");cancel.Margin=new Thickness(8,2,0,2);DockPanel.SetDock(cancel,Dock.Right);
        var summary=Line(actions,"",13);summary.VerticalAlignment=VerticalAlignment.Center;
        summary.TextWrapping=TextWrapping.NoWrap;summary.TextTrimming=TextTrimming.CharacterEllipsis;
        Action update=delegate{
            var selected=pending();
            allow.Content=selected.Length==0?P("允许所选应用","Allow selected","選択したアプリを許可"):
                String.Format(P("允许选中的 {0} 个应用",selected.Length==1?"Allow {0} app":"Allow {0} apps","{0} 件を許可"),selected.Length);
            allow.IsEnabled=selected.Length!=0 && LearningActive;
            summary.Text=selected.Length==0?P("未选中任何应用","No apps selected","未選択"):
                String.Join("  ·  ",selected.Select(c=>c.Name));
            summary.ToolTip=selected.Length==0?null:String.Join("\n",selected.Select(x=>x.Path));
        };
        Action filter=delegate{
            string query=search.Text.Trim();
            hint.Visibility=Visible(search.Text.Length==0);
            int count=0;
            foreach(var item in choices){
                bool show=item.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                    item.Path.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                item.Check.Visibility=Visible(show);if(show)count++;
            }
            notice.Visibility=Visible(count==0);
            if(count==0)notice.Text=choices.Count==0?P("没有其他可添加的应用。可以选择文件。","No other eligible apps. Browse for a file.",
                "追加できるアプリはありません。ファイルを選んでください。"):P("没有匹配的应用。","No matching apps.","一致するアプリがありません。");
            scroll.ScrollToTop();
        };
        search.TextChanged+=delegate{filter();};
        Button refresh=null,open=null;
        System.Threading.CancellationTokenSource icons=null;
        controls.Unloaded+=delegate{if(icons!=null)icons.Cancel();};
        Action<string[]> load=delegate(string[] paths){
            if(!LearningActive || !page.Children.Contains(controls))return;
            bool manual=paths!=null;
            if(icons!=null)icons.Cancel();
            list.IsEnabled=refresh.IsEnabled=open.IsEnabled=allow.IsEnabled=false;
            error.Visibility=Visibility.Collapsed;
            if(choices.Count==0){
                notice.Text=P("正在查找应用…","Looking for apps…","アプリを検索中…");
                notice.Visibility=Visibility.Visible;
            }
            var existing=learning.Apps.ToArray();
            // Executable identity and icons only. No titles or window contents.
            Task.Run(delegate{
                var items=new List<AppChoice>();
                try {
                    var candidates=paths??CorrectionWatch.RunningEditors();
                    foreach(string path in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
                        if(existing.Contains(path,StringComparer.OrdinalIgnoreCase) || !SelectableEditor(path))continue;
                        items.Add(new AppChoice{Path=path,Name=LearningAppName(path)});
                    }
                }catch{ /* Leave manual selection available if enumeration fails. */ }
                if(window.Dispatcher.HasShutdownStarted)return;
                window.Dispatcher.BeginInvoke(new Action(delegate{
                    if(exiting || !LearningActive || !page.Children.Contains(controls))return;
                    var selected=pending();
                    var keep=selected.Concat(choices.Where(c=>c.Check.Tag!=null)).Distinct().ToArray();
                    if(!manual){choices.Clear();choices.AddRange(keep);}
                    foreach(var item in items){
                        var prior=choices.FirstOrDefault(c=>String.Equals(c.Path,item.Path,StringComparison.OrdinalIgnoreCase));
                        if(prior==null){
                            item.Check=EditorChoice(item);
                            item.Check.Checked+=delegate{update();};
                            item.Check.Unchecked+=delegate{update();};
                            choices.Add(item);prior=item;
                        }
                        if(manual){prior.Check.Tag="manual";prior.Check.IsChecked=true;}
                    }
                    if(manual){
                        search.Clear();
                        if(items.Count!=paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()){
                            error.Text=P("已授权、受保护或不可用的文件已跳过。","Already allowed, protected or unavailable files were skipped.",
                                "許可済み・保護対象・利用不可のファイルは除外しました。");error.Visibility=Visibility.Visible;
                        }
                    }
                    list.Children.Clear();
                    var names=choices.ToLookup(c=>c.Name,StringComparer.OrdinalIgnoreCase);
                    foreach(var item in choices.OrderByDescending(c=>c.Check.IsChecked==true).ThenBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase)){
                        item.Detail.Text=names[item.Name].Count()>1?item.Path:Path.GetFileName(item.Path);
                        list.Children.Add(item.Check);
                    }
                    list.Children.Add(notice);
                    list.IsEnabled=refresh.IsEnabled=open.IsEnabled=true;filter();update();
                    icons=new System.Threading.CancellationTokenSource();
                    LoadEditorIcons(choices,page,controls,icons.Token);
                }));
            });
        };
        open=ActionButton(controls,P("＋ 选择文件…","＋ Browse…","＋ ファイル…"),delegate{
            try{
                var picker=new OpenFileDialog{Title=P("选择允许的应用","Choose apps","アプリを選択"),
                    Filter=P("本机应用","Applications","アプリ")+" (*.exe)|*.exe",CheckFileExists=true,Multiselect=true};
                if(picker.ShowDialog(window)==true)load(picker.FileNames);
            }catch{
                error.Text=P("无法打开文件选择器。","Could not open file picker.","ファイル選択を開けませんでした。");
                error.Visibility=Visibility.Visible;
            }
        });
        open.Margin=new Thickness(0);DockPanel.SetDock(open,Dock.Right);
        refresh=ActionButton(controls,P("刷新","Refresh","更新"),delegate{load(null);});
        refresh.Margin=new Thickness(0,0,8,0);DockPanel.SetDock(refresh,Dock.Right);
        controls.Children.Add(header);
        update();load(null);
    }
}
