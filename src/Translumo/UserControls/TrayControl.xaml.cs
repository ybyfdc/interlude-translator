using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Hardcodet.Wpf.TaskbarNotification;

namespace Translumo.Controls
{
    /// <summary>
    /// Interaction logic for TrayControl.xaml
    /// </summary>
    public partial class TrayControl : UserControl
    {
        public static readonly DependencyProperty SettingsOpeningCommandProperty = DependencyProperty.Register("SettingsOpeningCommand", typeof(ICommand), typeof(TrayControl));
        public static readonly DependencyProperty ChatOpeningCommandProperty = DependencyProperty.Register("ChatOpeningCommand", typeof(ICommand), typeof(TrayControl));
        public static readonly DependencyProperty StatusTextProperty = DependencyProperty.Register("StatusText", typeof(string), typeof(TrayControl), new PropertyMetadata("等待截图"));
        public static readonly DependencyProperty CaptureCommandProperty = DependencyProperty.Register(nameof(CaptureCommand), typeof(ICommand), typeof(TrayControl));
        public static readonly DependencyProperty WithdrawCommandProperty = DependencyProperty.Register(nameof(WithdrawCommand), typeof(ICommand), typeof(TrayControl));
        public static readonly DependencyProperty CaptureShortcutProperty = DependencyProperty.Register(nameof(CaptureShortcut), typeof(string), typeof(TrayControl), new PropertyMetadata("Shift+F"));
        public static readonly DependencyProperty CanWithdrawProperty = DependencyProperty.Register(nameof(CanWithdraw), typeof(bool), typeof(TrayControl), new PropertyMetadata(false));
        public ICommand CaptureCommand { get => (ICommand)GetValue(CaptureCommandProperty); set => SetValue(CaptureCommandProperty, value); }
        public ICommand WithdrawCommand { get => (ICommand)GetValue(WithdrawCommandProperty); set => SetValue(WithdrawCommandProperty, value); }
        public string CaptureShortcut { get => (string)GetValue(CaptureShortcutProperty); set => SetValue(CaptureShortcutProperty, value); }
        public bool CanWithdraw { get => (bool)GetValue(CanWithdrawProperty); set => SetValue(CanWithdrawProperty, value); }
        internal ContextMenu MenuForPreview => TiIcon.ContextMenu;
        public string StatusText { get => (string)GetValue(StatusTextProperty); set => SetValue(StatusTextProperty, value); }
        public void ShowError(string message) => TiIcon.ShowBalloonTip("幕间译 · 截图翻译未完成", message, BalloonIcon.Error);

        public ICommand SettingsOpeningCommand
        {
            get { return (ICommand)GetValue(SettingsOpeningCommandProperty); }
            set { SetValue(SettingsOpeningCommandProperty, value); }
        }

        public ICommand ChatOpeningCommand
        {
            get { return (ICommand)GetValue(ChatOpeningCommandProperty); }
            set { SetValue(ChatOpeningCommandProperty, value); }
        }
        

        public TrayControl()
        {
            InitializeComponent();
        }
    }
}
