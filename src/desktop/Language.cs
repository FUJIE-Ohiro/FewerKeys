using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Text.RegularExpressions;

internal static class L
{
    internal static string Language="zh";
    internal static string P(string zh,string en,string ja) {return Language=="en"?en:Language=="ja"?ja:zh;}
    static readonly Dictionary<string,string[]> Words=new Dictionary<string,string[]> {
        {"SenseVoice 组件目录结构异常。",new[]{"Unexpected SenseVoice package structure.","SenseVoice パッケージの構成が正しくありません。"}},
        {"SenseVoice 文件校验失败。",new[]{"SenseVoice file verification failed.","SenseVoice ファイルの検証に失敗しました。"}},
        {"SenseVoice 组件不完整。",new[]{"The SenseVoice package is incomplete.","SenseVoice の構成ファイルが不足しています。"}},
        {"SenseVoice 安装目录已存在。",new[]{"The SenseVoice installation folder already exists.","SenseVoice のインストール先が既に存在します。"}},
        {"SenseVoice 需要 64 位 Windows。",new[]{"SenseVoice requires 64-bit Windows.","SenseVoice には 64 ビット版 Windows が必要です。"}},
        {"SenseVoice 语音推理库版本不匹配。",new[]{"Incompatible SenseVoice runtime version.","SenseVoice の実行環境のバージョンが一致しません。"}},
        {"SenseVoice 文件不完整或校验失败。",new[]{"SenseVoice files are missing or failed verification.","SenseVoice のファイルが不足しているか、検証に失敗しました。"}},
        {"SenseVoice 无法读取模型文件。",new[]{"SenseVoice could not read the model file.","SenseVoice がモデルファイルを読み込めません。"}},
        {"SenseVoice 加载失败，请检查模型和可用内存。",new[]{"Could not load SenseVoice. Check model files and available RAM.","SenseVoice を読み込めません。モデルと空きメモリを確認してください。"}},
        {"SenseVoice 创建语音流失败。",new[]{"Could not start a SenseVoice audio stream.","SenseVoice の音声ストリームを開始できません。"}},
        {"SenseVoice 未返回完整的识别结果。",new[]{"SenseVoice returned an incomplete result. Please retry.","SenseVoice の認識結果が不完全です。再度お試しください。"}},
        {"正在加载本地语音模型…",new[]{"Loading the local speech model…","音声モデルを読み込み中…"}},
        {"正在加载本地整理模型…",new[]{"Loading the local editing model…","文章整理モデルを読み込み中…"}},
        {"原文",new[]{"original","原文"}},
        {"结果",new[]{"result","結果"}},
        {"建议",new[]{"suggestion","候補"}},
        {"已清除暂存的听写结果。",new[]{"Temporary result cleared.","一時結果を消去しました。"}},
        {"正在检测硬件…",new[]{"Checking hardware…","検出中…"}},
        {"正在重试…",new[]{"Retrying…","再試行中…"}},
        {"正在检查配置…",new[]{"Checking settings…","設定を確認中…"}},
        {"正在切换语音识别模型…",new[]{"Switching speech model…","音声モデル切り替え中…"}},
        {"下载 ",new[]{"Download ","ダウンロードしますか？ "}},
        {" 到这台电脑？\n\n预计下载 ",new[]{" to this device?\n\nSize: "," \n\n容量 "}},
        {"。请确认网络和磁盘空间充足。下载后会自动切换到此",new[]{". Check your connection and disk space. This will switch the ","。通信環境と空き容量を確認してください。完了後に"}},
        {"语音识别",new[]{"Speech","音声認識"}},
        {"文字整理",new[]{"Editing","文章整理"}},
        {"模型。",new[]{" model.","モデルを切り替えます。"}},
        {"下载本地模型",new[]{"Download model","モデル取得"}},
        {"正在准备下载 ",new[]{"Preparing ","準備中 "}},
        {"取消并退出",new[]{"Cancel and exit","キャンセルして終了"}},
        {"隐藏到托盘",new[]{"Hide to tray","トレイに格納"}},
        {"准备未完成",new[]{"Setup incomplete","準備未完了"}},
        {"准备本地听写",new[]{"Setting up speech","音声認識の準備"}},
        {"准备本地模型",new[]{"Preparing model","モデルの準備"}},
        {"请根据提示检查网络连接或可用磁盘空间，然后重试。",new[]{"Check your network and disk space, then retry.","ネットワークと空き容量を確認して再試行してください。"}},
        {"可以最小化窗口等待。完成后会自动返回听写界面。",new[]{"You can minimize this window. Dictation opens automatically when ready.","最小化できます。完了後、自動的に入力画面に戻ります。"}},
        {"退出",new[]{"Quit","終了"}},
        {"正在切换本地模型…",new[]{"Switching model…","切り替え中…"}},
        {"未安装",new[]{"Unavailable","未導入"}},
        {"当前使用的本地识别模型",new[]{"Active speech model","使用中の音声モデル"}},
        {"仅切换语音识别，保留文字整理设置",new[]{"Switch speech only","音声認識のみ変更"}},
        {"确认下载并切换语音识别模型",new[]{"Download and switch speech model","取得して音声モデルを変更"}},
        {"此模型尚未安装",new[]{"Model unavailable","未導入"}},
        {"推荐  ·  ",new[]{"Suggested · ","推奨 · "}},
        {"推荐下载 · ",new[]{"Get · ","推奨 · "}},
        {"下载 · ",new[]{"Get · ","取得 · "}},
        {"约 ",new[]{"~ ","約 "}},
        {"使用此模式",new[]{"Use this mode","このモードを使う"}},
        {"确认下载 ",new[]{"Download ","取得 "}},
        {"请按照安装说明配置 GGUF 和 llama.cpp，再点重新检测",new[]{"Check GPU, runtime and local model availability.","GPU、モデル、実行環境を確認してください。"}},
        {"未知",new[]{"Unknown","不明"}},
        {" 显存",new[]{" VRAM"," VRAM"}},
        {" 内存",new[]{" RAM"," メモリ"}},
        {"\n检测时空闲显存 ",new[]{"\nFree VRAM ","\n空き VRAM "}},
        {"   磁盘可用 ",new[]{"   Disk ","   空き容量 "}},
        {"日常",new[]{"Daily","標準"}},
        {"备选",new[]{"Plus","高精度"}},
        {"日常整理",new[]{"Everyday","日常用"}},
        {"本地整理",new[]{"Local","ローカル"}},
        {"保留原话",new[]{"Verbatim","原文保持"}},
        {"未开启",new[]{"Off","無効"}},
        {"原文输入",new[]{"Verbatim","原文入力"}},
        {"API 整理",new[]{"API edit","API 整理"}},
        {"AI 整理",new[]{"AI edit","AI 整理"}},
        {"点这里，单独轻按听写键开始，再按同一个键结束。",new[]{"Click here, tap a shortcut to start and tap again to finish.","ここをクリックし、キーを押して録音、もう一度押して終了。"}},
        {"点这里，按住快捷键说话，松开后结束。",new[]{"Click here. Hold to talk and release to finish.","押して話し、離して終了。"}},
        {"当前仅转写。选好文字模型或启用 API 后，",new[]{"Verbatim only. Set up a model or API to use ","現在は文字起こしのみ。モデルまたは API 設定後に "}},
        {" 可用 AI 整理。",new[]{" for editing."," で整理できます。"}},
        {"AI 可调整措辞和段落，有改动时可点“对照原文”核对。",new[]{"Review edits with Compare. AI may change wording and paragraphs.","AI が調整した内容を「原文比較」で確認できます。"}},
        {"切回本地",new[]{"Use local","ローカルへ"}},
        {"本地模型",new[]{"Local","ローカル"}},
        {"更换 API",new[]{"Change API","API 変更"}},
        {"启用 API",new[]{"Enable API","API を有効化"}},
        {"正在切换服务…",new[]{"Switching service…","切り替え中…"}},
        {"正在准备模型…",new[]{"Preparing model…","準備中…"}},
        {"API 整理  ·  ",new[]{"API · ","API · "}},
        {"本地  ·  仅转写",new[]{"Local · verbatim","ローカル · 原文"}},
        {"本地  ·  ",new[]{"Local · ","ローカル · "}},
        {" 整理",new[]{" editing"," 整理"}},
        {" 识别  ·  ",new[]{" speech · "," 認識 · "}},
        {"已复制",new[]{"Copied ","コピー済み "}},
        {"剪贴板正被占用，请稍后重试。",new[]{"Clipboard busy. Try again.","クリップボード使用中。再試行してください。"}},
        {"收起对照",new[]{"Hide","閉じる"}},
        {"查看建议",new[]{"Suggestion","候補を見る"}},
        {"对照原文",new[]{"Compare","原文比較"}},
        {"听写原文",new[]{"Original","原文"}},
        {"分行结果",new[]{"Formatted","改行付き"}},
        {"整理结果",new[]{"Edited","整理結果"}},
        {"听写结果",new[]{"Transcript","入力結果"}},
        {"  ·  未自动输入",new[]{" · Not inserted"," · 未入力"}},
        {"AI 建议  ·  仅供核对",new[]{"AI suggestion · review","AI 候補 · 要確認"}},
        {"复制原文",new[]{"Copy original","原文コピー"}},
        {"复制分行版",new[]{"Copy lines","改行コピー"}},
        {"复制结果",new[]{"Copy result","結果コピー"}},
        {"复制完整文字并保留换行",new[]{"Copy all lines","改行を含めてコピー"}},
        {"复制后手动粘贴到目标位置",new[]{"Copy and paste manually","手動で貼り付け"}},
        {"复制最近一次听写结果",new[]{"Copy last result","直前の結果をコピー"}},
        {"复制建议",new[]{"Copy suggestion","候補コピー"}},
        {"试写区未选中或位置已改变，请复制听写结果。",new[]{"Focus changed. Copy the result.","入力位置が変わりました。結果をコピーしてください。"}},
        {"未自动粘贴，请复制结果",new[]{"Not pasted. Copy the result.","未入力。結果をコピーしてください。"}},
        {"已请求粘贴，请核对",new[]{"Paste requested. Check text.","貼り付けを確認してください。"}},
        {"多行结果请复制后粘贴。",new[]{"Copy the multiline text manually.","複数行は手動で貼り付けてください。"}},
        {"已保留原文，请核对 AI 建议。",new[]{"Original kept. Check the suggestion.","原文を保持。候補をご確認ください。"}},
        {"正在录音，按 Esc 取消",new[]{"Recording · Esc to cancel","録音中 · Esc でキャンセル"}},
        {"正在识别…",new[]{"Transcribing…","認識中…"}},
        {"正在整理…",new[]{"Editing…","整理中…"}},
        {"听写未完成",new[]{"Dictation failed","入力失敗"}},
        {"听写完成",new[]{"Done","完了"}},
        {"已取消录音",new[]{"Cancelled","キャンセル済み"}},
        {"要将智能听写的文字交给 ",new[]{"Send text for editing to ","整理用の文字を "}},
        {" 整理吗？\n\n",new[]{"?\n\n"," に送信しますか？\n\n"}},
        {"这是本机服务。",new[]{"This service is local. ","端末内のサービスです。"}},
        {"文字将发送到这台远程服务器。",new[]{"Text will be sent to this remote server. ","リモートサーバーに送信します。"}},
        {"录音和原文听写留在本机。\n切回本地或退出应用后，本次 API 配置失效。",new[]{"Audio and verbatim dictation stay local.\nSwitch to local or quit to discard API settings.","録音と原文入力は端末内で処理します。\nローカルに戻すか終了すると API 設定は消去されます。"}},
        {"启用本次 API 整理",new[]{"Confirm API","API を確認"}},
        {"仅核对试写框中的新听写。切走或 90 秒后停止，修改不上传。",new[]{"Review new pad dictation only. Stops on blur or after 90 s. No edits uploaded.","入力欄の新規分のみ。移動または90秒後に停止。編集は送信しません。"}},
        {"本次计数　识别 {0}　整理 {1}　偏好 {2}　改主意 {3}　·　退出清空",new[]{"Session · Speech {0} · Editing {1} · Style {2} · Intent {3}","今回 · 認識 {0} · 整理 {1} · 好み {2} · 意図 {3}"}},
        {"等待本句插入试写框。",new[]{"Waiting for dictation.","録音待ち"}},
        {"无法确认文字范围，已跳过本句。",new[]{"Cannot verify text range.","範囲を確認できません。"}},
        {"改完本句后点核对。句子两端的续写不计入，90 秒后停止。",new[]{"Edit, then review within 90 s. Appended text excluded.","編集後90秒以内に確認してください。追記を除きます。"}},
        {"无法确定改动范围，已跳过本句。",new[]{"Range uncertain. Skipped.","範囲が不明です。"}},
        {"本句已编辑，核对后可选择修改原因。",new[]{"Review to label this edit.","変更理由を選択できます。"}},
        {"较长片段",new[]{"long text","長文"}},
        {"本句没有净修改，不计数。",new[]{"No net change.","変更なし"}},
        {"新增",new[]{"Added ","追加"}},
        {"删除",new[]{"Removed ","削除"}},
        {"已恢复识别原文　",new[]{"Original restored ","原文に復元 "}},
        {"改动范围　",new[]{"Changes ","変更 "}},
        {"　·　可选修改原因",new[]{" · Optional label"," · 理由は任意"}},
        {"已计数，不会自动改词。可继续试写。",new[]{"Counted. No automatic learning.","集計しました。自動学習はしません。"}},
        {"本句已忽略。",new[]{"Skipped.","除外しました。"}},
        {"FewerKeys · 随口写",new[]{"FewerKeys","FewerKeys · こえうち"}},
        {"独立版 B",new[]{"Beta","ベータ"}},
        {"历史记录",new[]{"History","履歴"}},
        {"停止听写并退出应用",new[]{"Quit dictation","入力を終了"}},
        {"退出应用",new[]{"Quit","終了"}},
        {"最小化并继续听写",new[]{"Minimize","最小化"}},
        {"试试听写",new[]{"Try dictation","入力テスト"}},
        {"本次校对",new[]{"Review edits","変更の確認"}},
        {"只核对开启后插入试写框的听写。编辑后点核对，自愿标记原因。修改内容不上传、不保存。",new[]{"Only review edits made in this pad. No edit tracking outside it.","この入力欄の修正のみ確認。修正内容は保存・送信しません。"}},
        {"取消录音",new[]{"Cancel","キャンセル"}},
        {"听写试用区",new[]{"Dictation pad","入力テスト"}},
        {"重新整理",new[]{"Rewrite","再整理"}},
        {"清除",new[]{"Clear","消去"}},
        {"清除暂存的听写结果，保留试写框内容",new[]{"Clear temporary result only. History and pad remain.","一時結果のみ消去。履歴と入力欄は残ります。"}},
        {"使用系统默认麦克风，听写结果可在这里复制。",new[]{"Using the default microphone.","既定のマイクを使います。"}},
        {"核对改动",new[]{"Review","変更確認"}},
        {"识别错了",new[]{"Speech","認識ミス"}},
        {"整理改错了",new[]{"Editing","整理ミス"}},
        {"个人偏好",new[]{"Style","好み"}},
        {"我改主意了",new[]{"Intent","意図変更"}},
        {"忽略",new[]{"Skip","スキップ"}},
        {"清空计数",new[]{"Reset","リセット"}},
        {"Qwen3-ASR  ·  本地",new[]{"Qwen3-ASR · Local","Qwen3-ASR · ローカル"}},
        {"API 服务",new[]{"API","API"}},
        {"重新检测硬件和模型文件",new[]{"Recheck hardware and models","ハードウェアとモデルの再確認"}},
        {"重新检测",new[]{"Refresh","再検出"}},
        {"仅转写",new[]{"Verbatim","文字起こし"}},
        {"服务地址",new[]{"Endpoint","サービス URL"}},
        {"模型名称",new[]{"Model","モデル名"}},
        {"API 密钥（仅本次使用，本机服务可留空）",new[]{"API key (session only, optional for local services)","API キー（今回のみ。ローカルは任意）"}},
        {"API 密钥",new[]{"API key","API キー"}},
        {"支持 OpenAI 兼容服务。仅发送待整理的文字，录音保留在本机。",new[]{"OpenAI compatible. Text only. Audio stays local.","OpenAI 互換。文字のみ送信。音声は端末内で処理。"}},
        {"关闭窗口后仍在系统托盘运行",new[]{"Keeps running in the tray when closed","閉じてもタスクトレイで動作します"}},
        {"自定义快捷键不可用，本次已恢复默认键。",new[]{"Custom shortcuts unavailable. Using defaults for this session.","設定したキーが使えないため、今回は既定のキーを使用します。"}},
        {"正在启动…",new[]{"Starting…","起動中…"}},
        {"安装进度",new[]{"Setup progress","進捗"}},
        {"重试",new[]{"Retry","再試行"}},
    };
    static readonly List<Action> updates=new List<Action>();
    internal static void Bind(DependencyObject node)
    {
        var block=node as TextBlock;
        var control=node as ContentControl;
        var element=node as FrameworkElement;
        if(block!=null && Words.ContainsKey(block.Text)) {
            string src=block.Text;updates.Add(delegate{block.Text=T(src);});
        }
        if(control!=null && control.Content is string && Words.ContainsKey((string)control.Content)) {
            string src=(string)control.Content;updates.Add(delegate{control.Content=T(src);});
        }
        if(element!=null && element.ToolTip is string && Words.ContainsKey((string)element.ToolTip)) {
            string src=(string)element.ToolTip;updates.Add(delegate{element.ToolTip=T(src);});
        }
        string name=AutomationProperties.GetName(node);
        if(!String.IsNullOrEmpty(name) && Words.ContainsKey(name)) updates.Add(delegate{AutomationProperties.SetName(node,T(name));});
        foreach(object child in LogicalTreeHelper.GetChildren(node)) if(child is DependencyObject)Bind((DependencyObject)child);
    }
    internal static void Refresh(){foreach(var a in updates)a();}
    internal static string T(string value)
    {
        if(String.IsNullOrEmpty(value)||Language=="zh")return value;
        bool en=Language=="en";
        string[] pair;
        if(Words.TryGetValue(value,out pair))return pair[en?0:1];
        string s=value;
        if(s.Contains("密钥") && !s.Contains("API"))return en?"Check API credentials. Do not put a key in the address.":"認証情報を確認し、URL にキーを含めないでください。";
        const string partialSense="SenseVoice 组件不完整，请先移走目录再重试。";
        if(s.StartsWith(partialSense,StringComparison.Ordinal))return (en?
            "SenseVoice is incomplete. Move this folder aside and try again. ":
            "SenseVoice が不完全です。このフォルダーを別の場所に移してから再度お試しください。 ")+s.Substring(partialSense.Length);
        if(s.Contains("不完整") && (s.Contains("组件")||s.Contains("程序")))return en?"Incomplete runtime. Check your installation.":"実行環境が不完全です。インストールを確認してください。";
        if(s.Contains("无法保存")||s.Contains("未能保存")||s.Contains("没有保存"))return en?"Could not save preferences.":"設定を保存できませんでした。";
        if(s.Contains("请重新检测"))return en?"Refresh the installed models.":"インストール済みモデルを再検出してください。";
        if(s.Contains("录音") && (s.Contains("超时")||s.Contains("缓冲区")))return en?"Recording failed. Try shorter dictation.":"録音失敗。短く分けてください。";
        if(s.Contains("请核对自定义"))return en?"Check the custom model path.":"モデルのパスを確認してください。";
        if(s.Contains("API") && (s.Contains("填写")||s.Contains("地址")||s.Contains("密钥")||s.Contains("主机")||s.Contains("HTTPS")))
            return en?"Check API address, model and key. Remote URLs require HTTPS.":"API URL、モデルとキーを確認してください。外部には HTTPS が必要です。";
        if(s.Contains("模型名称"))return en?"Check the model name.":"モデル名を確認してください。";
        if(s.Contains("确认输入") || s.Contains("输入焦点"))return en?"Focus changed. Copy the result.":"入力先が変わりました。結果をコピーしてください。";
        if(s.Contains("显存") && (s.Contains("日常")||s.Contains("推荐")))return en?"4B is recommended for everyday editing.":"日常の整理には 4B を推奨します。";
        if(s.Contains("本机适合"))return en?"4B is recommended. Select its card to download.":"4B を推奨。カードを選択してダウンロードできます。";
        if(s.Contains("显存") && s.Contains("原文") && !s.Contains("本次"))return en?"Check free memory. Try verbatim mode.":"空きメモリを確認し、原文入力をお試しください。";
        if(s.Contains("未检测到") && s.Contains("NVIDIA")) return en?"No compatible NVIDIA driver detected. Use verbatim or API.":"NVIDIA ドライバー未検出。原文入力または API をご利用ください。";
        if(s.Contains("语音推理"))return en?"Check the speech runtime and device.":"音声ランタイムとデバイスを確認してください。";
        if(s.Contains("麦克风"))return en?"Check the default microphone and Windows permissions.":"既定のマイクと Windows の権限を確認してください。";
        if(s.Contains("录音太短")||s.Contains("没有识别"))return en?"No speech detected. Please retry.":"音声を検出できません。もう一度お試しください。";
        if(s.Contains("校验失败"))return en?"File verification failed. Retry the download.":"ファイル検証に失敗。再試行してください。";
        if(s.Contains("下载失败")||s.Contains("组件准备失败"))return en?"Download failed. Check network and free disk space.":"取得失敗。ネットワークと空き容量を確認してください。";
        if(s.Contains("磁盘空间不足"))return en?"Not enough disk space.":"空き容量が不足しています。";
        if(s.Contains("请先结束"))return en?"Finish recording first.":"録音を終了してから操作してください。";
        if(s.Contains("加载失败")||s.Contains("未找到模型"))return en?"Model unavailable. Check files and memory.":"モデルと空きメモリを確認してください。";
        if(s.Contains("识别失败")||s.Contains("分段"))return en?"Recognition failed. Try shorter dictation.":"認識失敗。短く分けてお試しください。";
        if(s.Contains("API") && s.Contains("失败") && !s.Contains("原文"))return en?"API request failed. Check settings.":"API エラー。設定を確認してください。";
        foreach(string row in Patterns.Split('\n')) {
            var bits=row.Split('|');
            if(bits.Length==3)s=s.Replace(bits[0],bits[en?1:2].TrimEnd('\r'));
        }
        if(!en && Regex.IsMatch(s,@"[请录这输识别设载为辑试换仅开时语显选模组驱]") && !Regex.IsMatch(s,@"[ぁ-ヿ]"))return "設定を確認して、もう一度お試しください。";
        if(en && Regex.IsMatch(s,@"[\u4e00-\u9fff]"))return "Could not complete this step. Check settings and try again.";
        return s;
    }
    const string Patterns=@"右 Alt|Right Alt|右 Alt
右 Ctrl|Right Ctrl|右 Ctrl
左 Ctrl|Left Ctrl|左 Ctrl
左 Alt|Left Alt|左 Alt
左 Shift|Left Shift|左 Shift
左 Win|Left Win|左 Win
右 Win|Right Win|右 Win
右 Shift|Right Shift|右 Shift
未识别|Unknown|不明
本地整理|Local editing|ローカル整理
API 整理|API editing|API 整理
再按结束，Esc 取消|Tap again to finish, Esc to cancel|再度押して終了、Esc でキャンセル
正在本机识别…|Transcribing locally…|端末内で認識中…
正在通过 API 整理…|Editing via API…|API で整理中…
正在本机整理…|Editing locally…|端末内で整理中…
AI 已整理|Edited|整理済み
AI 未改动原文|No changes|変更なし
已单行输入，分行版可复制|Inserted as one line. Copy for line breaks.|1行で入力。改行版はコピーできます。
显存紧张，本次仅转写|Low VRAM · verbatim|VRAM 不足 · 原文入力
整理失败，已保留原文|Editing failed · original kept|整理失敗 · 原文保持
内容过长，已保留原文|Too long · original kept|長文のため原文を保持
格式受限，已保留原文|Invalid format · original kept|形式エラー · 原文保持
回复不完整，已保留原文|Incomplete · original kept|未完了 · 原文保持
回复过长，已保留原文，请核对建议|Long reply · review suggestion|長い応答 · 候補を確認
未选择文字模型，仅转写|No editor · verbatim|未選択 · 原文入力
文字模型不可用，仅转写|Editor unavailable · verbatim|編集モデルなし · 原文入力
API 不可用，仅转写|API unavailable · verbatim|API 無効 · 原文入力
整理设置已变，本次仅转写|Settings changed · verbatim|設定変更 · 原文入力
原文|Original|原文
 秒| s| 秒
正在下载|Downloading |取得中
正在检查|Checking |確認中
正在校验|Verifying |検証中
正在解包文字推理组件|Unpacking editor|実行環境を展開中
正在解包|Unpacking|展開中
独立语音推理库|speech runtime|音声ランタイム
语音识别模型|speech model |音声モデル
文字推理组件|editing runtime|編集ランタイム
约 |~ |約
（|(|（
）|)|）";
}
