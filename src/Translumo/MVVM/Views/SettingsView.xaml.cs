using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Translumo.MVVM.ViewModels;

namespace Translumo.MVVM.Views
{
    public partial class SettingsView : Window
    {
        private SettingsViewModel ViewModel => DataContext as SettingsViewModel;
        private double _standardWidth;

        public SettingsView()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            var area = SystemParameters.WorkArea;
            MinWidth = Math.Min(720, area.Width);
            MinHeight = Math.Min(560, area.Height);
            MaxWidth = area.Width;
            MaxHeight = area.Height;
            Height = Math.Min(Height, area.Height);
            Width = Math.Min(Width, area.Width);
            Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
            _standardWidth = ActualWidth;
            Activate();
        }

        private void wSettings_SourceInitialized(object sender, EventArgs e)
        {
            if (ViewModel != null) ViewModel.PropertyChanged += ViewModelOnPropertyChanged;
        }

        private void OnClosed(object sender, EventArgs e)
        {
            if (ViewModel != null) ViewModel.PropertyChanged -= ViewModelOnPropertyChanged;
        }

        private void ViewModelOnPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SettingsViewModel.AdditionPanelOpened) || _standardWidth <= 0) return;
            var area = SystemParameters.WorkArea;
            var targetWidth = Math.Min(_standardWidth + (ViewModel.AdditionPanelOpened ? 205 : 0), area.Width);
            if (Left + targetWidth > area.Right) Left = Math.Max(area.Left, area.Right - targetWidth);
            BeginAnimation(WidthProperty, new DoubleAnimation(targetWidth, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

        private void SnMenu_Loaded(object sender, RoutedEventArgs e)
        {
            if (SnMenu.SelectedIndex < 0 && SnMenu.Items.Count > 0) SnMenu.SelectedIndex = 0;
        }

        private void SnMenu_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count > 0 && ViewModel != null)
                ViewModel.NavigationItemSelectedCommand.Execute(e.AddedItems[0]);
        }
    }
}
