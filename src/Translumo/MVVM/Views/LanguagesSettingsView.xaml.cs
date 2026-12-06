using System.Windows.Controls;

namespace Translumo.MVVM.Views
{
    /// <summary>
    /// Interaction logic for LanguagesSettingsView.xaml
    /// </summary>
    public partial class LanguagesSettingsView : UserControl
    {
        private bool _loadingKey;
        private void OpenAiKeyBox_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm)
            {
                _loadingKey = true;
                OpenAiKeyBox.Password = vm.OpenAiApiKey ?? string.Empty;
                _loadingKey = false;
            }
        }
        private void OpenAiKeyBox_PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!_loadingKey && DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm)
                vm.OpenAiApiKey = OpenAiKeyBox.Password;
        }
        private void LlmKeyBox_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm)
            {
                _loadingKey = true;
                LlmKeyBox.Password = vm.LlmApiKey ?? string.Empty;
                _loadingKey = false;
            }
        }
        private void LlmKeyBox_PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!_loadingKey && DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm) vm.LlmApiKey = LlmKeyBox.Password;
        }
        private void DeeplKeyBox_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm)
            {
                _loadingKey = true;
                DeeplKeyBox.Password = vm.DeeplApiKey ?? string.Empty;
                _loadingKey = false;
            }
        }
        private void DeeplKeyBox_PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!_loadingKey && DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm) vm.DeeplApiKey = DeeplKeyBox.Password;
        }
        private void YandexKeyBox_Loaded(object sender, System.Windows.RoutedEventArgs e)
        {
            if (DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm)
            {
                _loadingKey = true;
                YandexKeyBox.Password = vm.YandexApiKey ?? string.Empty;
                _loadingKey = false;
            }
        }
        private void YandexKeyBox_PasswordChanged(object sender, System.Windows.RoutedEventArgs e)
        {
            if (!_loadingKey && DataContext is Translumo.MVVM.ViewModels.LanguagesSettingsViewModel vm) vm.YandexApiKey = YandexKeyBox.Password;
        }
        public LanguagesSettingsView()
        {
            InitializeComponent();
        }
    }
}
