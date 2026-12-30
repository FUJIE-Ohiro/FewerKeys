using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    string factoryPrompt="", personalPrompt="", promptPath;
    bool promptFailed, optionsSent;
    string promptPreviewId;
    TextBlock promptNotice;
    TextBox promptPreview;

    static bool ValidTemplate(string value)
    {
        return !String.IsNullOrWhiteSpace(value) && value.Length<=1600 &&
            !Regex.IsMatch(value,@"[\x00-\x09\x0b-\x1f\x7f-\x9f\u200b\u200e\u200f\u202a-\u202e\u2066-\u2069\ufeff\ud800-\udfff]|</?think(?:\s|>)|<\|.*?\|>",RegexOptions.IgnoreCase);
    }
    static string TemplateText(string value){return value.Replace("\r\n","\n").Replace('\r','\n').Trim();}

    void ReadPrompt(string dataDir)
    {
        promptPath=Path.Combine(dataDir,"writing.dpapi");
        if(!File.Exists(promptPath))return;
        try {
            if(new FileInfo(promptPath).Length>32768)throw new InvalidDataException();
            byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(promptPath),null,DataProtectionScope.CurrentUser);
            try {
                var value=Encoding.UTF8.GetString(plain);
                if(!ValidTemplate(value))throw new InvalidDataException();
                personalPrompt=value;
            } finally {Array.Clear(plain,0,plain.Length);}
        } catch {promptFailed=true;}
    }
    bool StorePrompt(string value)
    {
        if(value!=null && !ValidTemplate(value))return false;
        if(value==factoryPrompt)value=null;
        string tmp=promptPath+".new";
        try {
            if(File.Exists(tmp))File.Delete(tmp);
            if(value==null)File.Delete(promptPath);
            else {
                byte[] plain=Encoding.UTF8.GetBytes(value);
                try{File.WriteAllBytes(tmp,ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser));}
                finally{Array.Clear(plain,0,plain.Length);}
                if(File.Exists(promptPath))File.Replace(tmp,promptPath,null);else File.Move(tmp,promptPath);
            }
        } catch {return false;}
        personalPrompt=value??"";
        promptFailed=false;
        if(optionsSent)PushWritingOptions();
        return true;
    }
    void PushWritingOptions()
    {
        optionsSent=true;
        Send(new {op="writingOptions",template=personalPrompt,denoise=journal.Denoise});
    }
    void ForgetPromptPreview()
    {
        promptPreviewId=null;
        promptNotice=null;
        promptPreview=null;
    }
    void PromptPage()
    {
        var page=LearningHeader(P("我的提示词","My prompt","マイプロンプト"),LearningPage);
        PersonalNote(page,P("仅用于本地 AI 整理，API 仍使用默认模板。词条和应用风格会按需加入，不会写进模板。",
            "Edit the local AI prompt. API mode keeps the default. Words and app styles are added when needed and stay separate.",
            "端末内の AI 整理用です。API は初期版を使います。語句や文体は必要に応じて加え、テンプレートには保存しません。"));
        var editor=new TextBox{Style=(Style)window.FindResource("Field"),TextWrapping=TextWrapping.Wrap,
            AcceptsReturn=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Height=190,Padding=new Thickness(10),
            VerticalContentAlignment=VerticalAlignment.Top,Margin=new Thickness(0,8,0,2),
            Text=personalPrompt.Length>0?personalPrompt:factoryPrompt};
        page.Children.Add(editor);
        System.Windows.Automation.AutomationProperties.SetName(editor,P("本地整理提示词","Local editing prompt","端末内の整理用プロンプト"));
        var count=PersonalNote(page,"");
        var row=LearningActions(page);
        var note=Line(page,"",13);
        var sample=LearningCard(page);
        var heading=Line(sample,P("试写一句","Try a sentence","例文で試す"),16);
        heading.FontWeight=FontWeights.SemiBold;heading.Foreground=Brush("#172C29");
        var test=new TextBox{Style=(Style)window.FindResource("Field"),MaxLength=240,Padding=new Thickness(7),TextWrapping=TextWrapping.Wrap,
            Text=P("嗯，周五开会，不对，改到周四，地点不变。","Um, let's meet Friday, sorry, Thursday, same place.","ええと、会議は金曜、いや木曜です。場所は同じです。")};
        System.Windows.Automation.AutomationProperties.SetName(test,P("试写内容","Sample text","例文"));
        sample.Children.Add(test);
        var testRow=LearningActions(sample);
        promptNotice=Line(sample,"",13);
        promptPreview=new TextBox{Style=(Style)window.FindResource("ReviewField"),TextWrapping=TextWrapping.Wrap,IsReadOnly=true,
            MaxHeight=110,Visibility=Visibility.Collapsed};
        sample.Children.Add(promptPreview);
        Action recount=delegate{
            count.Text=TemplateText(editor.Text).Length+" / 1600   ·   "+P("仅本机加密保存，可随时还原","Encrypted locally, reset anytime","端末で暗号化・初期化可能");
            if(promptPreview!=null){promptPreviewId=null;promptPreview.Clear();promptPreview.Visibility=Visibility.Collapsed;promptNotice.Text="";}
            note.Text="";
        };
        editor.TextChanged+=delegate{recount();};test.TextChanged+=delegate{recount();};
        recount();
        if(promptFailed)note.Text=P("无法读取自定义模板，暂用出厂版本。","Could not load your template. Using default.","読み取りに失敗し、初期版を使用中です。");
        string invalid=P("请填写 1 至 1600 字，去掉特殊控制字符和模型标记。","Enter 1–1600 characters without control codes or model tags.","制御文字とモデル用タグを除き、1～1600文字で入力してください。");
        var save=ActionButton(row,P("保存到本机","Save locally","端末に保存"),delegate{
            string value=TemplateText(editor.Text);
            if(!ValidTemplate(value)){note.Text=invalid;return;}
            note.Text=StorePrompt(value)?P("已保存，下次本地整理生效。","Saved for the next local edit.","次のローカル整理から適用します。"):
                P("保存失败，原模板保留。","Save failed. Previous template retained.","保存できませんでした。前の設定を保持します。");
        });
        PersonalPrimary(save);
        ActionButton(row,P("还原出厂模板","Load default","初期版を読み込む"),delegate{
            editor.Text=factoryPrompt;
            note.Text=P("已载入出厂模板，保存后生效。","Default loaded. Save to apply.","保存すると初期版に戻ります。");
        });
        ActionButton(row,P("复制模板","Copy template","コピー"),delegate{
            try{Clipboard.SetText(editor.Text);note.Text=P("只复制了编辑框里的模板。","Only the template was copied.","テンプレートのみコピーしました。");}
            catch{note.Text=P("无法访问剪贴板。","Clipboard unavailable.","コピーできません。");}
        });
        ActionButton(testRow,P("本地试跑","Try locally","端末で実行"),delegate{
            string value=TemplateText(editor.Text);
            if(!ValidTemplate(value)){note.Text=invalid;return;}
            if(String.IsNullOrWhiteSpace(test.Text) || listening || editing!=null || promptPreviewId!=null ||
               !(size=="4b" || size=="7b" || size=="14b")){
                promptNotice.Text=P("请选择本地文字模型，空闲时输入样句再测试。","Choose a local model and enter a sample while idle.","アイドル時にローカルモデルと例文を選択してください。");return;
            }
            promptPreviewId=Guid.NewGuid().ToString("N");
            promptNotice.Text=P("正在本机试跑，首次可能需要加载模型…","Testing locally. The model may need to load…","端末で処理中。初回はモデルを読み込みます…");
            promptPreview.Visibility=Visibility.Collapsed;
            Send(new {op="tryTemplate",ticket=promptPreviewId,template=value,source=test.Text});
        });
        PersonalNote(sample,P("只测试上方提示词，不加词库和应用风格，不写入听写历史。","Tests your draft without vocabulary or style. No dictation history.","編集中の内容だけを使用。語句・文体は加えず履歴にも保存しません。"));
    }
    void TemplateResult(Map data)
    {
        if(promptPreviewId==null || !data.ContainsKey("ticket") || !Object.Equals(data["ticket"],promptPreviewId))return;
        promptPreviewId=null;
        bool ok=data.ContainsKey("text") && !String.IsNullOrWhiteSpace(data["text"] as string);
        promptNotice.Text=ok?P("试跑结果","Local preview","実行結果"):
            P("本地试跑未完成，请确认模型可用、显存充足。","Test unavailable. Check local model and memory.","モデルと空きメモリをご確認ください。");
        promptPreview.Text=ok?(string)data["text"]:"";
        promptPreview.Visibility=Visible(ok);
    }
}
