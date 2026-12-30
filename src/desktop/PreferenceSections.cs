using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Panel
{
    // One line per preference, with room for the labels to wrap at compact widths.
    static WrapPanel PreferenceRow(StackPanel stack,string label,bool header=false)
    {
        if(!header && stack.Children.Count>1)
            stack.Children.Add(new Border{Height=1,Background=Brush("#E7ECEB"),Margin=new Thickness(0,11,0,10)});
        var row=new Grid{Margin=new Thickness(0,0,0,header?14:0)};
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var title=Line(row,label,header?24:15);
        title.FontWeight=FontWeights.SemiBold;
        title.Foreground=Brush("#172C29");
        title.VerticalAlignment=VerticalAlignment.Center;
        title.Margin=new Thickness(0,2,12,2);
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        Grid.SetColumn(actions,1);
        row.Children.Add(actions);
        stack.Children.Add(row);
        return actions;
    }

    static TextBlock PreferenceNote(StackPanel stack,string text)
    {
        var note=Line(stack,text,13);
        note.Foreground=Brush("#667975");
        note.Margin=new Thickness(0,5,0,0);
        return note;
    }

    static Button PreferenceButton(System.Windows.Controls.Panel row,string text,Action action)
    {
        var button=ActionButton(row,text,action);
        button.Margin=new Thickness(8,0,0,0);
        button.Padding=new Thickness(12,6,12,6);
        button.Background=Brush("#E7F5F0");
        button.Foreground=Brush("#087C66");
        return button;
    }

    static ComboBox PreferenceList(StackPanel stack,string title,System.Collections.IEnumerable items,int index)
    {
        var row=PreferenceRow(stack,title);
        var picker=new ComboBox{ItemsSource=items,SelectedIndex=index,Width=178,Height=32,FontSize=13,
            VerticalContentAlignment=VerticalAlignment.Center,Foreground=Brush("#172C29")};
        System.Windows.Automation.AutomationProperties.SetName(picker,title);
        row.Children.Add(picker);
        return picker;
    }

    void InputPreference(StackPanel stack)
    {
        var method=PreferenceList(stack,P("输入方式","Input method","入力方法"),
            new[]{P("优先粘贴","Prefer paste","貼り付け優先"),P("仅整段粘贴","Paste only","一括貼り付けのみ"),
                P("逐字输入","Type each character","一文字ずつ入力")},!journal.PasteAll?2:journal.PasteOnly?1:0);
        var note=PreferenceNote(stack,"");
        Action describe=delegate{
            note.Text=journal.PasteOnly?P("整段粘贴会临时使用剪贴板。无法粘贴时，试试逐字输入。",
                "Pasting briefly uses the clipboard. If paste is blocked, try typing each character.",
                "一括貼り付けはクリップボードを一時使用します。貼り付けられない場合は一文字ずつ入力してください。"):
                journal.PasteAll?P("临时使用剪贴板。遇到图片、文件或富文本时，保留原内容并尝试逐字输入。",
                "Uses the clipboard briefly. For images, files or rich text, it keeps the clipboard intact and tries typing.",
                "クリップボードを一時使用します。画像やファイル、書式付きテキストは保持し、一文字ずつ入力を試みます。"):
                P("逐字输入不使用剪贴板。漏字或重复时，试试仅整段粘贴。",
                "Types without using the clipboard. For missing or repeated characters, try Paste only.",
                "クリップボードは使いません。文字の抜けや重複があれば一括貼り付けをお試しください。");
        };
        describe();
        method.SelectionChanged+=delegate{
            if(method.SelectedIndex<0)return;
            journal.PasteAll=method.SelectedIndex!=2;
            journal.PasteOnly=method.SelectedIndex==1;
            journal.Preferences();
            describe();
            Send(new {op="delivery",paste=journal.PasteAll});
        };
        InputDiagnostics(stack);
        var diagnostics=stack.Children.OfType<Expander>().LastOrDefault();
        if(diagnostics!=null){
            diagnostics.Foreground=Brush("#087C66");
            diagnostics.FontSize=13;
            diagnostics.Margin=new Thickness(0,7,0,0);
        }
    }

    void RetentionPreference(StackPanel stack)
    {
        var list=PreferenceList(stack,P("历史保留期限","Keep dictation history","履歴の保存期間"),
            new[]{P("不记录","Off","保存しない"),P("退出时清除","Until exit","終了時に削除"),
                P("1 小时","1 hour","1時間"),P("24 小时","24 hours","24時間"),P("7 天","7 days","7日"),
                P("30 天","30 days","30日"),P("仅限 20 条","Last 20 entries","直近 20 件のみ")},
            Array.IndexOf(Journal.Options,journal.Hours));
        var note=PreferenceNote(stack,"");
        Action describe=delegate{
            note.Text=journal.Hours==0?P("不保留听写历史或录音。","No dictation history or audio is saved.","履歴も録音も保存しません。"):
                journal.Hours==-1?P("仅在内存中保留最近 20 条文字，退出时清除。不存录音。",
                    "Last 20 texts in memory until exit. No audio saved.","最新 20 件をメモリに保持し、終了時に削除します。録音は保存しません。"):
                P("最多保存 20 条听写文字，仅在本机加密存储，不存录音。",
                    "Up to 20 entries, encrypted on this device. No audio saved.","直近 20 件まで端末内で暗号化します。録音は保存しません。");
        };
        describe();
        list.SelectionChanged+=delegate{
            if(list.SelectedIndex<0)return;
            int next=Journal.Options[list.SelectedIndex];
            if(next==journal.Hours)return;
            if(journal.Items.Any(i=>next==0 || next==-1 || next>0 && i.At<=DateTime.UtcNow.AddHours(-next).Ticks)){
                string warning=next==0?P("删除全部听写历史并停止记录？","Delete all dictation history and stop saving it?","すべての履歴を削除し、保存を停止しますか？"):
                    next==-1?P("删除磁盘上的历史，仅保留到本次退出？","Delete saved history from disk and keep it in memory until exit?",
                        "ディスク上の履歴を削除し、終了までメモリにだけ保持しますか？"):
                    P("删除超过新期限的听写历史？","Delete history older than the new limit?","新しい保存期間を過ぎた履歴を削除しますか？");
                if(!Ask(warning)){list.SelectedIndex=Array.IndexOf(Journal.Options,journal.Hours);return;}
            }
            journal.Hours=next;journal.Preferences();journal.Save();
            if(next==0){ticket=null;editing=null;ForgetCurrent();}
            Expire();describe();
        };
    }
}
