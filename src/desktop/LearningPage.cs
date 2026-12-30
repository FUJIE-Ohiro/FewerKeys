using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Panel
{
    StackPanel LearningHeader(string title,Action back)
    {
        ClosePage();settingsOpen=true;
        MarkSection("Personal");
        var page=Page();
        var head=new DockPanel{Margin=new Thickness(0,0,0,10)};
        page.Children.Add(head);
        if(back!=null){
            var previous=ActionButton(head,P("返回个性化","Back to personalization","個人設定に戻る"),back);
            previous.Background=Brush("#FFFFFF");
            previous.Foreground=Brush("#087C66");
            previous.Margin=new Thickness(8,0,0,0);
            DockPanel.SetDock(previous,Dock.Right);
        }
        Line(head,title,23).Foreground=Brush("#172C29");
        if(learning.Failed)Line(page,P("学习数据读写失败，已停用。请检查磁盘空间和权限。清空数据会删除原文件。",
            "Learning stopped after a storage error. Check space and permissions. Clearing data deletes the original file.",
            "保存データを読み書きできず、学習を停止しました。空き容量と権限をご確認ください。消去すると元のファイルも削除されます。"),14).Foreground=Brush("#A14424");
        return page;
    }

    static StackPanel LearningCard(StackPanel page)
    {
        var card=new StackPanel();
        page.Children.Add(new Border{BorderBrush=Brush("#E7ECEB"),BorderThickness=new Thickness(0,1,0,0),
            Padding=new Thickness(0,11,0,4),Margin=new Thickness(0,8,0,0),Child=card});
        return card;
    }

    static TextBlock PersonalNote(System.Windows.Controls.Panel container,string text)
    {
        var note=Line(container,text,13);
        note.Foreground=Brush("#667975");
        note.Margin=new Thickness(0,2,0,4);
        return note;
    }

    static StackPanel PersonalDetails(StackPanel parent,string header)
    {
        var content=new StackPanel{Margin=new Thickness(0,8,0,0)};
        parent.Children.Add(new Expander{Header=header,Content=content,Foreground=Brush("#087C66"),
            FontSize=13,Margin=new Thickness(0,9,0,5),HorizontalContentAlignment=HorizontalAlignment.Stretch});
        return content;
    }

    static void PersonalPrimary(Button button)
    {
        button.Background=Brush("#087C66");button.Foreground=Brush("#FFFFFF");
        button.FontWeight=FontWeights.SemiBold;
    }

    void PersonalRow(StackPanel page,string label,string info,string command,Action click,bool primary=false)
    {
        var row=new DockPanel();
        LearningCard(page).Children.Add(row);
        var action=ActionButton(row,command,click);
        action.IsEnabled=!learning.Failed;
        action.Margin=new Thickness(16,0,0,0);
        action.VerticalAlignment=VerticalAlignment.Center;
        action.MinWidth=80;
        action.Foreground=Brush("#087C66");action.Background=Brush("#E7F5F0");
        if(primary)PersonalPrimary(action);
        DockPanel.SetDock(action,Dock.Right);
        var description=new StackPanel();row.Children.Add(description);
        var name=Line(description,label,16);
        name.Margin=new Thickness(0,2,0,2);
        name.Foreground=Brush("#172C29");name.FontWeight=FontWeights.SemiBold;
        PersonalNote(description,info);
    }

    static void PersonalTool(StackPanel page,string path,string title,string description)
    {
        var row=new DockPanel{Margin=new Thickness(0,2,0,2)};
        page.Children.Add(row);
        var icon=new System.Windows.Shapes.Path{Data=System.Windows.Media.Geometry.Parse(path),
            Stroke=Brush("#087C66"),StrokeThickness=1.6,Width=24,Height=24,Margin=new Thickness(0,0,10,0),
            VerticalAlignment=VerticalAlignment.Top};
        row.Children.Add(icon);
        var label=Line(row,title,13);
        label.Width=78;label.FontWeight=FontWeights.SemiBold;
        PersonalNote(row,description);
    }

    static WrapPanel LearningActions(StackPanel page)
    {
        var row=new WrapPanel {Margin=new Thickness(0,4,0,0)};
        page.Children.Add(row);return row;
    }

    void SaveLearningPage(Action refresh,string counter=null)
    {
        if(counter!=null && learning.Enabled)learning.Count(counter);else learning.Save();
        PersonalNotice();
        if(learning.Failed){LearningPage();return;}
        var scroll=Get<ScrollViewer>("Workspace");
        double position=scroll.VerticalOffset;
        refresh();
        scroll.ScrollToVerticalOffset(position);
    }

    void LearningPage()
    {
        if(learning==null || setup || welcoming)return;
        var page=LearningHeader(P("个性化","Personalization","個人設定"),null);
        bool on=LearningActive;
        var local=new StackPanel();page.Children.Add(local);
        var status=new DockPanel();local.Children.Add(status);
        var privacy=on?PersonalDetails(local,P("学习范围与隐私","Learning and privacy","学習範囲とプライバシー")):local;
        PersonalNote(privacy,P("开启后，每次本地听写结束，最多用 20 秒核对你对刚输入片段的修改。仅限试写框和授权应用。遇到敏感输入、范围不明或 API 整理时跳过。",
            "After local dictation, check edits to the new text for up to 20 seconds in the pad and allowed apps. Detected sensitive inputs, uncertain ranges and API edits are skipped.",
            "オンにすると、試し入力欄と許可したアプリで、端末での音声入力直後の修正を最長20秒間確認します。機密と判定した入力・範囲不明・API 整理は除きます。"));
        PersonalNote(privacy,P("应用路径、短词、偏好、语境标识及近 30 天统计仅在本机加密保存。学习不保存整句，听写历史单独管理。可随时暂停、撤权或删除。",
            "App paths, terms, preferences, context fingerprints and 30 days of counts are encrypted on this device. Learning saves no full sentences. History is separate. Pause, revoke access or delete anytime.",
            "アプリのパス・語句・好み・文脈の識別情報と直近30日分の集計をこの端末で暗号化して保存します。全文は学習用に保存しません。履歴は別管理です。いつでも停止・許可の取り消し・消去ができます。"));
        if(!on && learning.Apps.Count>0)
            PersonalNote(local,P("重新开启会恢复以下授权，浏览器授权包含所有网站。","Turning learning back on restores access to the apps below. Browsers include all sites.",
                "再開時に以下の許可が復元されます。ブラウザでは全サイトが対象です。")+"\n"+String.Join(" · ",learning.Apps.Select(LearningAppName))).Foreground=Brush("#8F5516");
        if(!on && learning.Apps.Count==0)
            PersonalNote(local,P("开启后可多选应用。未授权前只在试写框学习。","Choose multiple apps after enabling. Only the pad is allowed until then.",
                "オンにしてからアプリを複数選択できます。許可するまでは試し入力欄のみが対象です。")).Foreground=Brush("#172C29");
        var toggle=ActionButton(on?(System.Windows.Controls.Panel)status:LearningActions(local),on?P("暂停学习","Pause learning","学習を停止"):
            P("同意并开启本机学习","Agree and enable","同意して学習を開始"),delegate{
            if(learning.Failed)return;
            StopLearningWatch(true);
            learning.Enabled=!on;
            learning.Save();
            PersonalNotice();
            if(LearningActive)LearningApps();else LearningPage();
        });
        toggle.IsEnabled=!learning.Failed;
        if(on){
            DockPanel.SetDock(toggle,Dock.Right);
            toggle.Background=Brush("#FFFFFF");toggle.BorderBrush=Brush("#E7ECEB");
            toggle.Foreground=Brush("#667975");toggle.Margin=new Thickness(8,0,0,0);
        }else PersonalPrimary(toggle);
        var heading=Line(status,P("本机学习","Local learning","端末内の学習"),17);
        heading.FontWeight=FontWeights.SemiBold;heading.Foreground=Brush("#172C29");
        heading.Margin=new Thickness(0,4,12,4);
        var state=Line(status,on?P("已开启","On","オン"):P("已关闭","Off","オフ"),13);
        state.VerticalAlignment=VerticalAlignment.Center;state.Foreground=Brush(on?"#087C66":"#667975");

        if(on || learning.Apps.Count>0){
            var names=learning.Apps.Select(LearningAppName).Take(3);
            string scope=learning.Apps.Count==0?P("仅试写框。选择常用应用后，才能学习其中的修改。",
                "Pad only. Choose apps to learn from edits there.","試し入力欄のみ。選んだアプリで修正を学習します。"):
                String.Join(" · ",names)+(learning.Apps.Count>3?"  +"+(learning.Apps.Count-3):"");
            PersonalRow(page,P("授权应用与风格","Apps and styles","許可したアプリと文体"),scope,
                on?P("选择应用（可多选）","Select multiple apps","アプリを複数選択"):P("管理授权","Manage access","許可を管理"),LearningApps,on);
        }
        int pending=learning.Rules.Count(r=>!r.Approved && learning.Ready(r));
        var summary=pending>0?String.Format(P("有 {0} 项修改等待确认。",pending==1?"{0} edit ready for review.":"{0} edits ready for review.","承認待ち {0} 件"),pending):
            learning.Rules.Count>0?String.Format(P("共 {0} 项，管理常用词和标点。",learning.Rules.Count==1?"{0} entry. Manage words and punctuation.":"{0} entries. Manage words and punctuation.","語句と句読点の設定 {0} 件"),learning.Rules.Count):
            P("反复修改的词和标点会在这里等你确认。","Review repeated edits to words and punctuation.","繰り返し修正した語句と句読点を確認できます。");
        PersonalRow(page,P("候选与规则","Candidates and rules","候補とルール"),summary,P("查看","Review","確認"),LearningRules);
        PersonalRow(page,P("我的提示词","My prompt","マイプロンプト"),
            P("调整本地 AI 的整理方式，保存前可以试写。","Try changes to local AI editing before saving.","端末内の AI 整理を調整し、保存前に試せます。"),
            P("编辑","Edit","編集"),PromptPage);
        var more=LearningCard(page);
        var actions=LearningActions(more);
        ActionButton(actions,P("本机报告","Local report","端末内レポート"),LearningReport).IsEnabled=!learning.Failed;
        ActionButton(actions,P("验证纠错","Test corrections","修正をテスト"),LearningCheckPage).IsEnabled=!learning.Failed;
        ActionButton(actions,P("反馈与提醒","Feedback and reminders","フィードバックと通知"),LearningFeedbackPage).IsEnabled=!learning.Failed;
        foreach(Button button in actions.Children){
            button.Background=Brush("#FFFFFF");button.Foreground=Brush("#087C66");
            button.BorderBrush=Brush("#E7ECEB");
        }
        PersonalNote(more,P("反馈只在本机预览或导出，不会自动上传。","Feedback is previewed or exported locally. Nothing is sent automatically.",
            "フィードバックは端末で確認・書き出しできます。自動送信はありません。")+
            (learning.NeverAsk?P(" 已关闭提醒。"," Reminders off."," 通知はオフです。"):""));

        var tools=PersonalDetails(more,P("浮窗操作","Floating toolbar","フローティングバーの操作"));
        PersonalTool(tools,FlagPath,P("小旗","Flag","旗"),P("标记本次有问题，仅在本机计数。再点一次撤销标记。",
            "Flag a problem locally. Click again to remove the flag.","端末に問題を記録します。もう一度押すと記録を取り消します。"));
        PersonalTool(tools,DotPath,P("圆点","Dot","丸印"),P("悬停查看学习状态。可点击时，取消这次学习或撤销降权，保留文字。",
            "Hover for status. When available, click to cancel this sample or undo a penalty without changing the text.",
            "カーソルを合わせると状態を表示します。押せるときは文字を残して今回の学習や優先度の変更を取り消せます。"));
        PersonalTool(tools,DropChangePath,P("橡皮","Eraser","消しゴム"),P("只撤销这次个人纠正，保留其他 AI 整理。无法核对原位置时，可在面板复制。",
            "Undo the personal correction and keep other AI edits. If the original field cannot be verified, copy from the panel.",
            "今回の個人修正だけ取り消し、ほかの AI 整理は残します。元の位置を確認できないときは画面からコピーできます。"));
        var data=PersonalDetails(more,P("备份、清空与撤销授权","Backup, deletion and access","バックアップ・削除・許可の取り消し"));
        var storage=LearningActions(data);
        ActionButton(storage,P("备份学习数据（含词表）","Back up data with word list","語彙を含めてバックアップ"),delegate{
            if(Ask(P("此 JSON 备份未加密，包含应用路径和修改前后的短词，可能涉及隐私。请保存在安全位置。继续导出？",
                "This unencrypted JSON file includes app paths and original and corrected words. Choose a secure location. Export?",
                "暗号化されていない JSON ファイルにアプリのパスや修正前後の語句が含まれます。安全な場所に書き出しますか？")))ExportLearning(false);
        }).IsEnabled=!learning.Failed;
        var revoke=ActionButton(storage,P("清空学习数据并撤销授权","Clear data and revoke access","学習データと許可を消去"),delegate{
            if(!Ask(P("停用学习，删除本机学习统计、词条、整理偏好、自定义提示词及应用授权？听写历史和已导出的文件不受影响。此操作无法撤销。",
                "Turn off learning and delete all counts, rules, preferences, custom prompts and app permissions? History and exported files stay intact. This cannot be undone.",
                "学習を停止し、集計・語彙・設定・カスタムプロンプト・アプリの許可をすべて消去しますか？履歴と書き出したファイルは残ります。元には戻せません。")))return;
            StopLearningWatch(true);
            if(!StorePrompt(null)){
                MessageBox.Show(window,P("无法清除模板。未删除学习档案。","Could not clear the template. Learning data retained.","テンプレート削除に失敗しました。学習データは保持します。"));
                return;
            }
            learning.Clear();PersonalNotice();LearningPage();
        });
        revoke.Foreground=Brush("#A14424");revoke.Background=Brush("#FFFFFF");
        revoke.BorderBrush=Brush("#E7ECEB");
    }

    void LearningRules()
    {
        var page=LearningHeader(P("候选与规则","Candidates and rules","候補とルール"),LearningPage);
        PersonalNote(page,P("同一应用改过 3 次后，你可以确认这项修改。词条还需要 2 种语境，确认后默认由本地 AI 结合句意判断。",
            "Review a change after three edits in one app. Words need two contexts. By default, local AI uses the sentence to decide.",
            "同じアプリで3回修正すると承認できます。語句は2つの文脈が必要です。承認後は端末の AI が文脈で判断します。"));
        var guidance=PersonalDetails(page,P("适用范围与误改风险","Where rules apply and what can go wrong","適用範囲と誤修正のリスク"));
        PersonalNote(guidance,P("旧版词条也按语境建议。标点只在原应用生效。原文输入与 API 整理不使用规则。",
            "Older terms also use contextual suggestions. Punctuation stays within one app. Verbatim and API modes skip rules.",
            "旧版の語句も文脈に合わせて提案します。句読点はアプリ別です。原文・API 整理では適用しません。"));
        PersonalNote(guidance,P("固定替换可能误改同音词，需单独确认。反馈错误后会降低优先级或暂停。",
            "Fixed replacements may change valid words and need separate approval. Negative feedback lowers priority or pauses a rule.",
            "固定置換は正しい語句も変更しうるため別途確認します。誤りの報告により優先度が下がるか一時停止します。"));
        if(!learning.Enabled)Line(page,P("学习已停用，所有规则已暂停。","Learning is off. All rules are paused.","学習を停止しているため、すべてのルールは一時停止中です。"),14);
        if(learning.Rules.Count==0)Line(page,P("还没有候选。可先验证纠错流程。","No candidates yet. Try a correction test.","まだ候補はありません。修正をテストできます。"),16);
        ActionButton(LearningActions(page),P("验证纠错","Test corrections","修正をテスト"),LearningCheckPage).IsEnabled=!learning.Failed;
        string empty=P("无句号","No period","句点なし");
        foreach(var rule in learning.Rules.OrderByDescending(r=>r.Paused).ThenBy(r=>r.Approved).ThenByDescending(r=>learning.Ready(r)).ThenByDescending(r=>r.Count)) {
            var card=LearningCard(page);
            bool word=rule.Kind=="word",ready=learning.Ready(rule);
            int contexts=word?learning.Contexts(rule):0;
            string status=!rule.Approved?(ready?P("待确认","Ready for review","承認待ち"):P("收集中","Collecting examples","学習中")):
                !learning.Enabled || rule.Paused?P("已暂停","Paused","一時停止中"):
                learning.IsActive(rule)?P("已启用","Enabled","有効"):P("冲突，已跳过","Conflict, skipped","競合のため適用外");
            string scope=rule.Approved && rule.Global?P("跨应用","Across apps","アプリ共通"):P("仅在此处","Only here","ここだけ");
            string type=!word?P("标点","Punctuation","句読点"):rule.Fixed?P("固定替换","Fixed replacement","固定置換"):
                P("按语境建议","Contextual hint","文脈に応じた候補");
            var title=status+"   ·   "+type+(rule.Approved?"   ·   "+scope:"");
            var badge=PersonalNote(card,title);
            badge.Foreground=Brush(rule.Paused?"#8F5516":ready?"#087C66":"#667975");
            var pair=(String.IsNullOrEmpty(rule.Before)?empty:rule.Before)+"   →   "+(String.IsNullOrEmpty(rule.After)?empty:rule.After);
            var change=Line(card,pair,17);
            change.FontWeight=FontWeights.SemiBold;change.Foreground=Brush("#172C29");
            var progress=String.Format(P("{0} 次修改",rule.Count==1?"{0} edit":"{0} edits","修正 {0} 回"),rule.Count);
            if(word)progress+="   ·   "+String.Format(P("语境 {0}/2","Contexts {0}/2","文脈 {0}/2"),contexts);
            var origin=PersonalNote(card,LearningAppName(rule.App)+"   ·   "+progress);
            if(rule.App!="@pad")origin.ToolTip=rule.App;
            if(rule.Mistakes>0) {
                var reason=rule.Paused?P("收到错误反馈，已暂停。恢复后再使用。","Paused after negative feedback. Resume to use again.",
                    "誤りの報告により一時停止しています。再開後に使用します。"):
                    P("收到错误反馈，已降低该建议的优先级。","Lower priority after negative feedback.","誤りの報告により候補の優先度を下げました。");
                Line(card,reason,13).Foreground=Brush("#8F5516");
            }else if(word && !rule.Global && rule.Count>=3 && contexts<2)
                Line(card,P("在不同句子中纠正同一词条，可积累更多语境。",
                    "Correct the same word in another sentence to add context.",
                    "別の文で同じ語句を直すと、文脈の例が増えます。"),13);
            var row=LearningActions(card);
            if(rule.Paused && rule.Approved)
                ActionButton(row,word?P("恢复语境建议","Resume as hint","文脈候補として再開"):P("恢复标点规则","Resume punctuation","句読点を再開"),delegate{
                    if(!LearningActive || !learning.Ready(rule))return;
                    StopLearningWatch(true);rule.Mistakes=0;rule.Paused=rule.Fixed=false;
                    SaveLearningPage(LearningRules,"approval");
                }).IsEnabled=LearningActive && ready;
            if(!rule.Approved || rule.Global)
                ActionButton(row,rule.Paused?P("限本应用","Limit to this app","このアプリに限定"):P("仅在此处启用","Use only here","ここだけで使う"),delegate{
                    if(learning.Failed || (!rule.Approved && (!LearningActive || !learning.Ready(rule))))return;
                    StopLearningWatch(true);rule.Global=rule.Fixed=false;rule.Approved=true;SaveLearningPage(LearningRules,"approval");
                }).IsEnabled=rule.Approved || (LearningActive && ready);
            if(word && !rule.Global && !rule.Paused)
                ActionButton(row,P("跨应用建议","Suggest across apps","他のアプリでも提案"),delegate{
                    if(!LearningActive || !learning.Ready(rule) || rule.Paused || learning.Contexts(rule)<2)return;
                    if(!Ask(pair+"\n\n"+P("允许在其他应用（含未授权学习的应用）的本地 AI 整理中也参考该词？规则将改为按语境建议，不增加读取权限。",
                        "Suggest this word during local AI editing across apps, including apps without learning access? This switches to contextual hints and grants no extra read access.",
                        "許可していないアプリを含め、他のアプリでもこの語句を端末の AI 整理で参照しますか？文脈に応じた提案に切り替え、読み取り対象は増やしません。")))return;
                    StopLearningWatch(true);rule.Fixed=false;rule.Global=rule.Approved=true;SaveLearningPage(LearningRules,"shareApproval");
                }).IsEnabled=LearningActive && ready && contexts>=2;
            if(word && rule.Approved && !rule.Paused){
                if(rule.Fixed)
                    ActionButton(row,P("改为语境建议","Use as hint","文脈候補に戻す"),delegate{
                        StopLearningWatch(true);rule.Fixed=false;SaveLearningPage(LearningRules);
                    });
                else if(ready && contexts>=2)
                    ActionButton(row,P("固定替换…","Fixed replacement…","固定置換…"),delegate{
                        if(!LearningActive || !rule.Approved || rule.Paused || !learning.IsActive(rule) || learning.Contexts(rule)<2)return;
                        var target=rule.Global?P("全部适用的应用（含未授权学习的应用）","All eligible apps, including those without learning access","対象の全アプリ（学習を未許可のものも含む）"):
                            LearningAppName(rule.App);
                        if(!Ask(pair+"\n"+target+"\n\n"+P("要改为固定替换吗？本地识别可优先考虑右侧词条，整理后匹配到左侧词时可能直接替换，即使原意正确。请仅用于确定不会混淆的词语。",
                            "Enable fixed replacement? Local recognition may favor the right term. After editing, matches can be replaced even when the original word is correct. Use only for unambiguous terms.",
                            "固定置換に変更しますか？音声認識で右側の語を優先し、元の語が正しくても整理後に左側の語を置き換えることがあります。曖昧さのない語だけに使ってください。")))return;
                        StopLearningWatch(true);rule.Mistakes=0;rule.Fixed=true;SaveLearningPage(LearningRules);
                    }).IsEnabled=LearningActive && learning.IsActive(rule);
            }
            if(rule.Approved && !rule.Paused)
                ActionButton(row,P("停用规则","Disable rule","無効にする"),delegate{
                    StopLearningWatch(true);rule.Approved=rule.Global=rule.Fixed=false;SaveLearningPage(LearningRules,"disableRule");
                });
            ActionButton(row,P("删除","Delete","削除"),delegate{
                if(!Ask(P("删除这项修改及其累计次数？","Delete this edit and its count?","この修正と回数を削除しますか？")))return;
                StopLearningWatch(true);learning.Rules.Remove(rule);SaveLearningPage(LearningRules);
            });
        }
    }

    void LearningReport()
    {
        var page=LearningHeader(P("本机报告","Local report","端末内レポート"),LearningPage);
        LearningHealth(page);
        var card=PersonalDetails(page,P("听写与输入统计","Dictation and input counts","音声入力と出力の集計"));
        var days=new[]{1,7,30};
        Action<string,string> show=(key,label)=>{
            var row=new Grid();
            card.Children.Add(row);
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2.5,GridUnitType.Star)});
            Line(row,label,13);
            for(int i=0;i<days.Length;i++){
                row.ColumnDefinitions.Add(new ColumnDefinition());
                string value=key==null?String.Format(P("近 {0} 天","{0}d","直近{0}日"),days[i]):learning.Total(key,days[i]).ToString();
                var cell=Line(row,value,13);
                Grid.SetColumn(cell,i+1);cell.HorizontalAlignment=HorizontalAlignment.Right;
                if(key==null)cell.FontWeight=FontWeights.SemiBold;
            }
        };
        show(null,P("发生次数","Event count","回数"));
        show("dictation",P("有转写结果","Transcribed","文字起こし"));
        show("ai",P("请求整理","AI requests","AI 整理の要求"));
        show("fallback",P("未直接采用 AI 整理","No automatic AI result","AI 結果の未適用"));
        show("failure",P("未完整输入","Incomplete delivery","入力未完了"));
        show("focusFailure",P("　焦点或输入框","　Focus or field","　入力先の確認"));
        show("clipboardFailure",P("　剪贴板","　Clipboard","　クリップボード"));
        show("dispatchFailure",P("　系统未完整接收","　Dispatch","　入力要求の受付"));
        show("unverified",P("外部输入请求（发出时）","External requests sent","他アプリへの入力要求数"));
        show("undo",P("请求恢复原文","Restore requests","原文復元の要求"));
        show("retry",P("请求重新整理","Rewrite requests","再整理の要求"));
        show("copy",P("手动复制","Manual copies","手動コピー"));
        show("edited",P("检测到修改","Edits observed","検出した修正"));
        show("reverted",P("改回原文","Reverted to transcript","原文への修正"));
        show("candidate",P("新增候选","New candidates","追加された候補"));
        show("issue",P("主动标记问题","Flagged by user","手動の問題マーク"));
        show("pasteIssue",P("　粘贴后标记","　After pasting","　貼り付け後"));
        show("typingIssue",P("　逐字输入后标记","　After typing","　一文字ずつ入力後"));
        var review=PersonalDetails(page,P("已确认规则的检查结果","Approved rule checks","承認済みルールの検証結果"));
        var rowActions=LearningActions(review);
        var results=new StackPanel();review.Children.Add(results);
        Action runChecks=delegate{
            results.Children.Clear();
            var checks=learning.RunCases();
            if(checks.Count==0)Line(results,P("暂无可检查的规则。","No rules to check yet.","検証できるルールはまだありません。"));
            else Line(results,String.Format(P("通过 {0} / {1}","Passed {0} of {1}","合格 {0} / {1}"),checks.Count(c=>c.Value),checks.Count),16);
            foreach(var test in checks.OrderBy(c=>c.Value)) {
                string verdict=test.Value?P("通过","Pass","合格"):P("未通过","Fail","不合格");
                Line(results,verdict+"   "+test.Key.Replace("@pad",P("试写框","Pad","試し入力欄")),13).Foreground=Brush(test.Value?"#07654F":"#A14424");
            }
        };
        runChecks();
        ActionButton(rowActions,P("重新检查","Retest","再検証"),runChecks);
        ActionButton(LearningActions(page),P("预览反馈","Preview feedback","フィードバックを確認"),LearningFeedbackPage);
    }

    void LearningFeedbackPage()
    {
        if(learning==null || setup || welcoming)return;
        if(learning.Failed){LearningPage();return;}
        var page=LearningHeader(P("反馈预览","Feedback preview","フィードバックの確認"),LearningPage);
        PersonalNote(page,P("只包含近 30 天的汇总次数，不含听写内容、词条或应用信息。没有配置反馈服务器。导出只保存本机文件，是否分享由你决定。",
            "Only 30-day counts, without dictated text, words or app details. There is no feedback server. Export saves a local file for you to share if you wish.",
            "直近30日の集計のみです。音声入力の内容、語彙、アプリ情報は含まれません。送信先サーバーはありません。端末に書き出したファイルを共有するかはご自身で決められます。"));
        string summary=FeedbackSummary();
        var preview=new TextBox{Style=(Style)window.FindResource("ReviewField"),Text=summary,IsReadOnly=true,
            IsUndoEnabled=false,MaxHeight=360,Margin=new Thickness(0,8,0,3)};
        page.Children.Add(preview);
        var notice=Line(page,"",13);notice.Visibility=Visibility.Collapsed;
        var row=LearningActions(page);
        ActionButton(row,P("复制以上统计","Copy shown counts","表示中の集計をコピー"),delegate{
            try {
                Clipboard.SetText(preview.Text);
                notice.Text=P("已复制预览中的统计，未发送。","Preview copied. Nothing sent.","プレビューをコピーしました。送信していません。");
            } catch(Exception) {
                notice.Text=P("剪贴板正忙，请稍后重试。","Clipboard busy. Try again.","クリップボードが使用中です。");
            }
            notice.Visibility=Visibility.Visible;
        });
        ActionButton(row,P("导出统计文本…","Export counts…","集計を書き出す…"),delegate{
            string latest=FeedbackSummary();
            if(latest!=summary) {
                preview.Text=summary=latest;
                notice.Text=P("统计已更新，请核对后再次点击导出。","Counts changed. Check the updated preview and click Export again.",
                    "集計が変わりました。内容を確認し、もう一度書き出しを選んでください。");notice.Visibility=Visibility.Visible;
                return;
            }
            notice.Visibility=Visibility.Collapsed;ExportLearning(true);
        });
        ActionButton(row,P("不分享，返回","No thanks, go back","共有せずに戻る"),delegate{
            if(FeedbackDue())PostponeFeedback(false);
            LearningPage();
        });
        var card=LearningCard(page);
        Line(card,P("反馈邀请","Feedback invitations","フィードバックのご案内"),17).FontWeight=FontWeights.SemiBold;
        if(learning.NeverAsk)Line(card,P("不再提醒。仍可随时主动预览。","Reminders are off. You can still preview anytime.","通知はオフです。いつでもご自身で確認できます。"),13);
        else if(!learning.Enabled)Line(card,P("本机学习关闭时不提醒。","No invitations while learning is off.","学習がオフの間は通知しません。"),13);
        else if(learning.NextAskUtc>DateTime.UtcNow.Ticks && learning.NextAskUtc<DateTime.MaxValue.Ticks)
            Line(card,String.Format(P("{0} 前不再提醒。","No further invitations before {0}.","{0} まで通知しません。"),
                new DateTime(learning.NextAskUtc,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd")),13);
        else Line(card,P("仅在同类问题反复出现时提醒。","Only occasional invitations for recurring issues.",
            "同じ種類の問題が続く場合のみご案内します。"),13);
        PersonalNote(PersonalDetails(card,P("何时提醒","When reminders appear","通知の条件")),P("最近 30 天有 20 次听写，且近 7 天同类问题出现 3 次，才提醒一次。若你已在同一种输入方式下主动标记 3 次，可能提前提醒。可随时预览或拒绝。没有连接反馈服务器。",
            "After 20 dictations in 30 days, you may see a reminder for 3 similar issues in 7 days. Three flags on the same input method may trigger it sooner. Review or decline anytime. No feedback server is connected.",
            "30日で20回入力し、7日で同種の問題が3回発生した場合にご案内します。同じ方法で3回問題をマークすると早めに表示することがあります。いつでも確認・拒否できます。送信先はありません。"));
        var options=LearningActions(card);
        if(learning.NeverAsk)ActionButton(options,P("恢复低频提醒","Resume occasional reminders","通知を再開"),delegate{
            PostponeFeedback(false);LearningFeedbackPage();
        });
        else {
            ActionButton(options,P("30 天内不提醒","Pause for 30 days","30日間通知しない"),delegate{PostponeFeedback(false);LearningFeedbackPage();});
            ActionButton(options,P("永不提醒","Never remind me","今後通知しない"),delegate{PostponeFeedback(true);LearningFeedbackPage();});
        }
    }
}
