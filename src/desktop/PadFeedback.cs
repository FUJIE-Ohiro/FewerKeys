using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

// Local, opt-in review of one known insertion. There is no backend or persistence
// interface here. Only four counts survive the end of an individual review.
internal sealed class PadFeedback
{
    readonly TextBox pad;
    readonly CheckBox optIn;
    readonly StackPanel area;
    readonly TextBlock note, totals;
    readonly WrapPanel reasons;
    readonly Button check;
    readonly int[] counts = new int[4];
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(90) };
    bool pending;
    int start, length, total;
    string original, printed;

    internal PadFeedback(Window view)
    {
        pad = (TextBox)view.FindName("Pad");
        optIn = (CheckBox)view.FindName("ReviewOptIn");
        area = (StackPanel)view.FindName("FeedbackArea");
        reasons = (WrapPanel)view.FindName("EditReasons");
        check = (Button)view.FindName("CheckEdit");
        note = (TextBlock)view.FindName("EditNote");
        totals = (TextBlock)view.FindName("EditCounts");
        check.Click += delegate { Compare(); };
        var ids = new[] { "MarkSpeech", "MarkEditor", "MarkStyle", "MarkIntent", "SkipEdit" };
        for (int i = 0; i < ids.Length; i++)
        {
            int index = i;
            ((Button)view.FindName(ids[i])).Click += delegate { Mark(index); };
        }
        ((Button)view.FindName("ResetCounts")).Click += delegate {
            Array.Clear(counts, 0, counts.Length);
            ShowCounts();
        };
        optIn.Checked += delegate {
            area.Visibility = Visibility.Visible;
            ShowCounts();
            Discard(L.T("仅核对试写框中的新听写。切走或 90 秒后停止，修改不上传。"));
            pad.Focus();
            RestartTimer();
        };
        optIn.Unchecked += delegate {
            timer.Stop();
            Discard("");
            area.Visibility = Visibility.Collapsed;
        };
        timer.Tick += delegate { Stop(); };
        view.Deactivated += delegate { Stop(); };
        view.Closed += delegate { Stop(); Array.Clear(counts, 0, counts.Length); };
        var zone = (Grid)view.FindName("DictationZone");
        view.GotKeyboardFocus += delegate {
            if (optIn.IsChecked == true && !zone.IsKeyboardFocusWithin) Stop();
        };
    }

    void ShowCounts()
    {
        totals.Text = String.Format(L.T("本次计数　识别 {0}　整理 {1}　偏好 {2}　改主意 {3}　·　退出清空"),
            counts[0], counts[1], counts[2], counts[3]);
    }

    void RestartTimer()
    {
        timer.Stop();
        timer.Start();
    }

    internal void Stop()
    {
        if (optIn.IsChecked == true) optIn.IsChecked = false;
    }

    void Discard(string status)
    {
        pad.TextChanged -= Changed;
        pending = false;
        start = length = total = 0;
        original = printed = null;
        note.Text = status;
        reasons.Visibility = check.Visibility = Visibility.Collapsed;
    }

    internal void Recording(bool inPad)
    {
        if (optIn.IsChecked != true) return;
        if (!inPad) { Stop(); return; }
        Discard(L.T("等待本句插入试写框。"));
        pending = true;
        RestartTimer();
    }

    static string Normal(string s) { return s.Replace("\r\n", "\n"); }

    internal void Inserted(int offset, int size, string text, string raw)
    {
        if (!pending || optIn.IsChecked != true) return;
        pending = false;
        start = offset;
        length = size;
        total = pad.Text.Length;
        if (start < 0 || length <= 0 || start + length > total ||
            Normal(pad.Text.Substring(start, length)) != Normal(text))
        {
            Discard(L.T("无法确认文字范围，已跳过本句。"));
            return;
        }
        printed = Normal(text);
        original = String.IsNullOrEmpty(raw) ? printed : Normal(raw);
        check.Visibility = Visibility.Visible;
        note.Text = L.T("改完本句后点核对。句子两端的续写不计入，90 秒后停止。");
        pad.TextChanged += Changed;
        RestartTimer();
    }

    void Changed(object sender, TextChangedEventArgs args)
    {
        // Only edit offsets and lengths are used until the user asks to compare.
        // Treat additions at either edge as unrelated writing. Fail closed for
        // whole replacements, compound edits, and edits crossing a boundary.
        string uncertain = L.T("无法确定改动范围，已跳过本句。");
        if (args.Changes.Count != 1) { Discard(uncertain); return; }
        foreach (var change in args.Changes)
        {
            int a = change.Offset, b = a + change.RemovedLength;
            int delta = change.AddedLength - change.RemovedLength;
            if (a < 0 || b > total) { Discard(uncertain); return; }
            total += delta;
            if (b <= start) start += delta;
            else if (a < start + length)
            {
                if (a < start || b > start + length || change.RemovedLength >= length)
                {
                    Discard(uncertain);
                    return;
                }
                length += delta;
                reasons.Visibility = Visibility.Collapsed;
                check.Visibility = Visibility.Visible;
                note.Text = L.T("本句已编辑，核对后可选择修改原因。");
            }
        }
    }

    static string Fragment(string text)
    {
        return text.Length > 20 ? L.T("较长片段") : "「" + text.Replace("\n", " ") + "」";
    }

    void Compare()
    {
        if (printed == null || check.Visibility != Visibility.Visible) return;
        if (pad.Text.Length != total || start < 0 || length <= 0 || start + length > total)
        {
            Discard(L.T("无法确认文字范围，已跳过本句。"));
            return;
        }
        string final = Normal(pad.Text.Substring(start, length));
        if (printed == final)
        {
            note.Text = L.T("本句没有净修改，不计数。");
            return;
        }
        int left = 0, right = 0, max = Math.Min(printed.Length, final.Length);
        while (left < max && printed[left] == final[left]) left++;
        while (right < max - left && printed[printed.Length-1-right] == final[final.Length-1-right]) right++;
        if (left > 0 && Char.IsHighSurrogate(printed[left-1])) left--;
        if (right > 0 && Char.IsLowSurrogate(printed[printed.Length-right])) right--;
        string before = printed.Substring(left, printed.Length - left - right);
        string after = final.Substring(left, final.Length - left - right);
        string difference = before.Length == 0 ? L.T("新增") + Fragment(after)
            : after.Length == 0 ? L.T("删除") + Fragment(before)
            : Fragment(before) + " → " + Fragment(after);
        note.Text = (original == final ? L.T("已恢复识别原文　") : L.T("改动范围　"))
            + difference + L.T("　·　可选修改原因");
        pad.Focus();
        check.Visibility = Visibility.Collapsed;
        reasons.Visibility = Visibility.Visible;
    }

    void Mark(int index)
    {
        if (reasons.Visibility != Visibility.Visible || printed == null) return;
        bool counted = index < counts.Length;
        if (counted) counts[index]++;
        ShowCounts();
        pad.Focus();
        Discard(counted ? L.T("已计数，不会自动改词。可继续试写。") : L.T("本句已忽略。"));
    }
}
