using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace PasteType;

public partial class MainWindow : Window
{
    private CancellationTokenSource? _typing;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Editor.Focus();
        Closed += (_, _) => _typing?.Cancel();
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
            return;

        ProgressPanel.Visibility = Visibility.Collapsed;
        UpdateEditorState();
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        Editor.Clear();
        Status.Text = "准备就绪 · Esc 可取消";
        Editor.Focus();
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_typing is not null)
        {
            _typing.Cancel();
            return;
        }

        ProgressPanel.Visibility = Visibility.Collapsed;
        string text = Editor.Text.Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0)
            return;

        bool codeMode = CodeMode.IsChecked == true;
        bool hasControlKeys = text.Contains('\n') || text.Contains('\t');
        if (hasControlKeys && !codeMode && AllowControlKeys.IsChecked != true)
        {
            Status.Text = "内容含换行或制表符。勾选上方选项后再开始。";
            return;
        }
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))
        {
            Status.Text = "内容含其他控制字符，请删除后再试。";
            return;
        }

        if (codeMode)
            text = ExpandIndentTabs(text);

        var characters = text.EnumerateRunes().ToArray();
        int countdownSeconds = SelectedNumber(CountdownChoice);
        int intervalMs = SelectedNumber(IntervalChoice);
        nint ownWindow = new WindowInteropHelper(this).Handle;
        int sent = 0;
        using var cancellation = new CancellationTokenSource();
        _typing = cancellation;
        SetTypingState(true);
        TypingProgress.Maximum = characters.Length;
        UpdateTypingProgress(0, characters.Length);
        ProgressPanel.Visibility = Visibility.Visible;

        try
        {
            await CountDownAsync(countdownSeconds, cancellation.Token);
            CheckCancellation(cancellation.Token);
            nint target = KeyboardInput.ForegroundWindow;
            if (target == 0 || target == ownWindow)
            {
                Status.Text = "未切到目标窗口，请重试。";
                return;
            }

            nint focusedControl = KeyboardInput.GetFocusedControl(target);
            Status.Text = "正在输入 · Esc 可取消";

            bool CanSend()
            {
                CheckCancellation(cancellation.Token);
                if (KeyboardInput.ForegroundWindow != target ||
                    (focusedControl != 0 && KeyboardInput.GetFocusedControl(target) != focusedControl))
                {
                    Status.Text = $"目标焦点已变更，已停止（{sent}/{characters.Length}）。";
                    return false;
                }
                if (KeyboardInput.ModifierPressed)
                {
                    Status.Text = $"检测到修饰键按住，已停止（{sent}/{characters.Length}）。";
                    return false;
                }
                return true;
            }

            bool CheckSent(bool succeeded)
            {
                if (!succeeded)
                    Status.Text = $"Windows 未能发送完整输入（已发送 {sent}/{characters.Length}）。";
                return succeeded;
            }

            foreach (Rune character in characters)
            {
                if (!CanSend() || !CheckSent(KeyboardInput.SendCharacter(character)))
                    return;

                sent++;
                UpdateTypingProgress(sent, characters.Length);
                if (codeMode && character.Value == '\n')
                {
                    await WaitBetweenCharactersAsync(Math.Max(intervalMs, 30), cancellation.Token);
                    if (!CanSend() || !CheckSent(KeyboardInput.ClearAutoIndent()))
                        return;
                }

                if (sent < characters.Length)
                {
                    await WaitBetweenCharactersAsync(intervalMs, cancellation.Token);
                    if (!codeMode && character.Value is '\n' or '\t')
                        focusedControl = KeyboardInput.GetFocusedControl(target);
                }
            }

            Status.Text = $"已发送 {sent} 个字符。";
        }
        catch (OperationCanceledException)
        {
            Status.Text = $"已取消（{sent}/{characters.Length}）。";
        }
        finally
        {
            _typing = null;
            SetTypingState(false);
        }
    }

    private static string ExpandIndentTabs(string text)
    {
        const int tabWidth = 4;
        var result = new StringBuilder(text.Length);
        int columns = 0;
        bool atIndent = true;
        foreach (char character in text)
        {
            if (atIndent && character == '\t')
            {
                int spaces = tabWidth - columns % tabWidth;
                result.Append(' ', spaces);
                columns += spaces;
                continue;
            }

            result.Append(character);
            if (character == '\n')
            {
                columns = 0;
                atIndent = true;
            }
            else if (atIndent && character == ' ')
            {
                columns++;
            }
            else
            {
                atIndent = false;
            }
        }
        return result.ToString();
    }

    private async Task CountDownAsync(int seconds, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        int shown = 0;
        while (timer.Elapsed.TotalSeconds < seconds)
        {
            CheckCancellation(token);
            int remaining = Math.Max(1, (int)Math.Ceiling(seconds - timer.Elapsed.TotalSeconds));
            if (shown != remaining)
            {
                Status.Text = $"{remaining} 秒后开始，请点击目标输入框。";
                shown = remaining;
            }
            await Task.Delay(15, token);
        }
    }

    private static async Task WaitBetweenCharactersAsync(int intervalMs, CancellationToken token)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            CheckCancellation(token);
            int remaining = Math.Max(1, intervalMs - (int)timer.ElapsedMilliseconds);
            await Task.Delay(Math.Min(remaining, 15), token);
        }
        while (timer.ElapsedMilliseconds < intervalMs);
    }

    private static void CheckCancellation(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (KeyboardInput.EscapePressed)
            throw new OperationCanceledException();
    }

    private static int SelectedNumber(ComboBox comboBox) =>
        int.Parse((string)((ComboBoxItem)comboBox.SelectedItem).Tag, CultureInfo.InvariantCulture);

    private void SetTypingState(bool isTyping)
    {
        Editor.IsReadOnly = isTyping;
        TimingOptions.IsEnabled = !isTyping;
        AllowControlKeys.IsEnabled = !isTyping;
        CodeMode.IsEnabled = !isTyping;
        StartButton.Content = isTyping ? "取消" : "开始输入";
        UpdateEditorState();
    }

    private void UpdateTypingProgress(int sent, int total)
    {
        TypingProgress.Value = sent;
        long percent = 100L * sent / total;
        ProgressText.Text = $"{sent:N0} / {total:N0} · {percent}%";
    }

    private void UpdateEditorState()
    {
        bool hasText = Editor.Text.Length > 0;
        EditorHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        StartButton.IsEnabled = hasText || _typing is not null;
        ClearButton.IsEnabled = hasText && _typing is null;
    }
}
