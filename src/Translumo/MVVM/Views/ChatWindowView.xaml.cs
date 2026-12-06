using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using Translumo.MVVM.ViewModels;

namespace Translumo.MVVM.Views
{
    public partial class ChatWindowView : Window
    {
        [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        public ChatWindowView()
        {
            InitializeComponent();
            Loaded += (_, __) => FitToWorkArea();
            SizeChanged += (_, e) => UpdateCharacterStage(e.NewSize.Width);
        }

        private void FitToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            MinWidth = Math.Min(720, area.Width);
            MinHeight = Math.Min(560, area.Height);
            MaxWidth = area.Width;
            MaxHeight = area.Height;
            Width = Math.Min(Width, area.Width);
            Height = Math.Min(Height, area.Height);
            Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
            UpdateCharacterStage(Width);
        }

        private void UpdateCharacterStage(double width)
        {
            var showArtwork = width >= 920;
            StageColumn.Width = new GridLength(showArtwork ? 408 : 0);
            CharacterStage.Visibility = showArtwork ? Visibility.Visible : Visibility.Collapsed;
        }
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (Application.Current is App app && !app.IsExiting)
            {
                e.Cancel = true;
                if (DataContext is ChatWindowViewModel vm) vm.HideToTray();
            }
            base.OnClosing(e);
        }
        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 1 && e.ButtonState == MouseButtonState.Pressed) DragMove();
        }
        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            if (DataContext is ChatWindowViewModel vm)
            {
                vm.PanelMinimizeRequested += OnPanelMinimizeRequested;
                vm.ErrorNotificationRequested += message => TrayWidget.ShowError(message);
                Closed += (_, __) => { vm.PanelMinimizeRequested -= OnPanelMinimizeRequested; vm.Model.EndTranslation(); };
            }
            // The panel minimizes before capture; only translated text overlays need capture exclusion.
        }
        private void OnPanelMinimizeRequested(bool minimize)
        {
            WindowState = minimize ? WindowState.Minimized : WindowState.Normal;
            if (!minimize) Activate();
        }
    }
}
