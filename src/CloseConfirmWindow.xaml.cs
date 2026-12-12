using System.Windows;
using LlamaManager.Services;

namespace LlamaManager;

/// <summary>
/// 关闭窗口时的确认窗口（参考 UU 加速器的退出逻辑）：
/// 让用户在「隐藏到后台」与「退出程序」之间选择，并可勾选「不再提示」。
/// </summary>
public partial class CloseConfirmWindow : Window
{
    public CloseConfirmWindow(CloseAction current, bool neverAsk)
    {
        InitializeComponent();

        if (current == CloseAction.Exit)
            RadioExit.IsChecked = true;
        else
            RadioTray.IsChecked = true;

        CheckNeverAsk.IsChecked = neverAsk;
    }

    /// <summary>用户选择的关闭行为。</summary>
    public CloseAction SelectedAction { get; private set; } = CloseAction.MinimizeToTray;

    /// <summary>用户是否勾选了「不再提示」。</summary>
    public bool NeverAsk { get; private set; }

    /// <summary>用户是否确认了操作（点「确定」）。</summary>
    public bool Confirmed { get; private set; }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        SelectedAction = RadioExit.IsChecked == true ? CloseAction.Exit : CloseAction.MinimizeToTray;
        NeverAsk = CheckNeverAsk.IsChecked == true;
        Confirmed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Confirmed = false;
        DialogResult = false;
        Close();
    }
}
