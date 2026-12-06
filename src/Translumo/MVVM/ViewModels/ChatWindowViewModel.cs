using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Linq;
using Translumo.Processing;
using Translumo.Translation.Configuration;
using Translumo.Infrastructure.Language;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Translumo.Dialog;
using Translumo.HotKeys;
using Translumo.Infrastructure;
using Translumo.Infrastructure.Constants;
using Translumo.MVVM.Models;
using Translumo.Services;
using Translumo.Update;
using Translumo.Utils;
using RelayCommand = Microsoft.Toolkit.Mvvm.Input.RelayCommand;

namespace Translumo.MVVM.ViewModels
{
    public sealed class ChatWindowViewModel : BindableBase
    {
        public ChatWindowModel Model { get; set; }
        public bool ChatWindowIsVisible
        {
            get => _chatWindowIsVisible;
            set => SetProperty(ref _chatWindowIsVisible, value);
        }

        public ICommand ShowHideSettingsCommand => new RelayCommand(OnShowHideSettings);
        public ICommand ShowHideChatCommand => new RelayCommand(OnShowHideChat);
        public ICommand LoadedCommand => new RelayCommand(OnLoadedCommand);
        public ICommand CaptureCommand => new RelayCommand(() => HotKeysManagerOnOnceTranslateKeyPressed(this, EventArgs.Empty));
        public ICommand WithdrawCommand => new RelayCommand(() => Model.EndTranslation());
        public ICommand MinimizeCommand => new RelayCommand(() => PanelMinimizeRequested?.Invoke(true));
        public ICommand ExitCommand => new RelayCommand(() => { Model.EndTranslation(); App.Quit(); });
        public ICommand HideToTrayCommand => new RelayCommand(HideToTray);
        public void HideToTray() { ChatWindowIsVisible = false; }
        public event Action<string> ErrorNotificationRequested;
        public event Action<bool> PanelMinimizeRequested;
        public TranslationConfiguration Translation { get; }
        public LanguageChoice[] SourceLanguages { get; } = new[] { Languages.English, Languages.Chinese, Languages.Japanese, Languages.Korean, Languages.Russian }.Select(l => new LanguageChoice(l)).ToArray();
        public LanguageChoice[] TargetLanguages { get; } = Enum.GetValues<Languages>().Select(l => new LanguageChoice(l)).ToArray();
        public string CaptureShortcut => _hotKeysServiceManager.GetRegisteredKeyCaption(nameof(HotKeysConfiguration.OnceTranslateKey));
        public string WithdrawShortcut => _hotKeysServiceManager.GetRegisteredKeyCaption(nameof(HotKeysConfiguration.TranslationStateKey));
        private SnapshotState _snapshotState = SnapshotState.Idle;
        private bool _selecting;
        private string _lastMessage = "准备就绪。框选你想阅读的文字，即可开始翻译。";
        public string LastMessage { get => _lastMessage; private set => SetProperty(ref _lastMessage, value); }
        public bool IsBusy => _snapshotState is SnapshotState.Recognizing or SnapshotState.Translating;
        public bool CanWithdraw => _snapshotState is SnapshotState.Recognizing or SnapshotState.Translating or SnapshotState.Showing;
        public string StatusTitle => _snapshotState switch
        {
            SnapshotState.Recognizing => "正在识别文字",
            SnapshotState.Translating => "正在翻译",
            SnapshotState.Showing => "译文已显示",
            SnapshotState.Withdrawn => "译文已撤回",
            SnapshotState.Failed => "本次翻译未完成",
            _ => "等待截图"
        };
        public string StatusDetail => _snapshotState switch
        {
            SnapshotState.Recognizing => "正在读取本次框选区域。",
            SnapshotState.Translating => "正在获取译文；你也可以重新截图或撤回。",
            SnapshotState.Showing => "可手动撤回译文。切换到其他应用时会撤回本次译文。",
            SnapshotState.Withdrawn => "准备好后，可以再截一次图。",
            SnapshotState.Failed => "请查看下方提示，检查语言或翻译服务后重试。",
            _ => "由你决定何时翻译。鼠标悬停不会撤回已显示的译文。"
        };
        public string StatusColor => _snapshotState == SnapshotState.Failed ? "#FF93AD" : IsBusy ? "#EBCF9D" : "#E0B9EC";

        public sealed class LanguageChoice
        {
            public Languages Value { get; }
            public string Label { get; }
            public LanguageChoice(Languages value) { Value = value; Label = value switch { Languages.English => "英语", Languages.Chinese => "简体中文", Languages.Japanese => "日语", Languages.Korean => "韩语", Languages.Russian => "俄语", _ => value.ToString() }; }
        }

        private void OnSnapshotStateChanged(SnapshotState state)
        {
            _snapshotState = state;
            foreach (var name in new[] { nameof(StatusTitle), nameof(StatusDetail), nameof(StatusColor), nameof(IsBusy), nameof(CanWithdraw) }) OnPropertyChanged(name);
        }

        private bool _chatWindowIsVisible = true;
        private bool _hasUpdates = false;

        private readonly DialogService _dialogService;
        private readonly IServiceProvider _serviceProvider;
        private readonly ILogger _logger;
        private readonly HotKeysServiceManager _hotKeysServiceManager;
        private readonly UpdateManager _updateManager;

        public ChatWindowViewModel(ChatWindowModel model, HotKeysServiceManager hotKeysManager, ChatUITextMediator chatTextMediator, UpdateManager updateManager, 
            DialogService dialogService, IServiceProvider serviceProvider, ILogger<ChatWindowViewModel> logger, TranslationConfiguration translationConfiguration)
        {
            this.Model = model;
            Translation = translationConfiguration;
            model.SnapshotStateChanged += OnSnapshotStateChanged;
            this._logger = logger;
            this._dialogService = dialogService;
            this._serviceProvider = serviceProvider;
            this._hotKeysServiceManager = hotKeysManager;
            this._updateManager = updateManager;

            hotKeysManager.SelectAreaKeyPressed += HotKeysManagerOnSelectAreaKeyPressed;
            hotKeysManager.TranslationStateKeyPressed += HotKeysManagerOnTranslationStateKeyPressed;
            hotKeysManager.ChatVisibilityKeyPressed += HotKeysManagerOnChatVisibilityKeyPressed;
            hotKeysManager.SettingVisibilityKeyPressed += HotKeysManagerOnSettingVisibilityKeyPressed;
            hotKeysManager.ShowSelectionAreaKeyPressed += HotKeysManagerOnShowSelectionAreaKeyPressed;
            hotKeysManager.OnceTranslateKeyPressed += HotKeysManagerOnOnceTranslateKeyPressed;
            hotKeysManager.WindowStyleChangeKeyPressed += HotKeysManagerOnWindowStyleChangeKeyPressed;
            chatTextMediator.TextRaised += ChatTextMediatorOnTextRaised;
            chatTextMediator.ClearTextsRaised += ChatTextMediatorOnClearTextsRaised;
            hotKeysManager.Configuration.PropertyChanged += (_, __) => { OnPropertyChanged(nameof(CaptureShortcut)); OnPropertyChanged(nameof(WithdrawShortcut)); };
        }

        private void HotKeysManagerOnSettingVisibilityKeyPressed(object sender, EventArgs e)
        {
            OnShowHideSettings();
        }

        private void ChatTextMediatorOnTextRaised(object sender, TranslatedEventArgs e)
        {
            Model.AddChatItem(e.Text, e.TextType);
            LastMessage = e.Text;
            if (e.TextType == TextTypes.Error) ErrorNotificationRequested?.Invoke(e.Text);
        }

        private void ChatTextMediatorOnClearTextsRaised(object sender, EventArgs e)
        {
            Model.ClearAllChatItems();
        }


        private void HotKeysManagerOnChatVisibilityKeyPressed(object sender, EventArgs e)
        {
            OnShowHideChat();
        }

        private void HotKeysManagerOnTranslationStateKeyPressed(object sender, EventArgs e)
        {
            if (Model.TranslationIsRunning)
            {
                Model.EndTranslation();
            }
            else
            {
                HotKeysManagerOnOnceTranslateKeyPressed(sender, e);
            }
        }

        private void HotKeysManagerOnSelectAreaKeyPressed(object sender, EventArgs e)
        {
            HotKeysManagerOnOnceTranslateKeyPressed(sender, e);
        }

        private void HotKeysManagerOnShowSelectionAreaKeyPressed(object sender, EventArgs e)
        {
            if (!Model.CaptureConfiguration.CaptureArea.IsEmpty)
            {
                _dialogService.ShowWindowDialog<SelectionAreaWindow>(out _, Model.CaptureConfiguration.CaptureArea);
            }
        }

        private async void HotKeysManagerOnOnceTranslateKeyPressed(object sender, EventArgs e)
        {
            if (_selecting || _dialogService.WindowIsOpened<SelectionAreaWindow>()) return;
            _selecting = true;
            var sourceWindow = CaptureWindowContext.GetExternalForeground();
            bool wasVisible = ChatWindowIsVisible;
            try
            {
                Model.EndTranslation();
                LastMessage = "拖动框选文字，松开鼠标开始翻译。按 Esc 取消。";
                HideToTray();
                _dialogService.CloseWindow<SettingsViewModel>();
                await Task.Delay(160);
                if (sourceWindow == IntPtr.Zero) sourceWindow = CaptureWindowContext.GetExternalForeground();
                var result = _dialogService.ShowWindowDialog<SelectionAreaWindow>(out var window);
                if (result == true)
                {
                    LastMessage = $"本次区域：{window.SelectedArea.Width:0} × {window.SelectedArea.Height:0} 像素。";
                    CaptureWindowContext.Restore(sourceWindow);
                    Model.OnceTranslation(window.SelectedArea, sourceWindow);
                }
                else
                {
                    LastMessage = "已取消框选，等待下一次截图。";
                    CaptureWindowContext.Restore(sourceWindow);
                    if (wasVisible) OnShowHideChat();
                }
            }
            catch (Exception ex)
            {
                LastMessage = "无法开始框选：" + ex.Message;
                _logger.LogError(ex, "Selection failed");
                ErrorNotificationRequested?.Invoke(LastMessage);
            }
            finally { _selecting = false; }
        }

        private void HotKeysManagerOnWindowStyleChangeKeyPressed(object sender, EventArgs e)
        { Model.EndTranslation(); }

        private void OnShowHideSettings()
        {
            if (!_dialogService.CloseWindow<SettingsViewModel>())
            {
                var scope = _serviceProvider.CreateScope();
                var viewModel = scope.ServiceProvider.GetService<SettingsViewModel>();
                viewModel.HasUpdates = _hasUpdates;
                _dialogService.ShowWindowAsync(viewModel, () =>
                {
                    scope.Dispose();
                    GC.Collect(2);
                });
            }
        }

        private void OnShowHideChat()
        {
            ChatWindowIsVisible = true;
            PanelMinimizeRequested?.Invoke(false);
        }

        private void OnLoadedCommand()
        {
            if (_startupHandled) return;
            _startupHandled = true;
            if (Environment.GetCommandLineArgs().Contains("--render-preview")) return;
            SendHelpText();
            _logger.LogInformation("Background ready; screenshot shortcut registered={Registered}",
                _hotKeysServiceManager.GetHotKeyRegistrationStatus(nameof(HotKeysConfiguration.OnceTranslateKey)));
            if (!_hotKeysServiceManager.GetHotKeyRegistrationStatus(nameof(HotKeysConfiguration.OnceTranslateKey)))
            {
                LastMessage = "截图快捷键被其他程序占用。请退出旧版翻译软件，或在设置中更换快捷键。";
                ErrorNotificationRequested?.Invoke(LastMessage);
            }
            if (!Environment.GetCommandLineArgs().Contains("--show")) HideToTray();
            // This customized trial does not advertise upstream releases as compatible updates.
        }



        private bool _startupHandled;
        private void SendHelpText()
        {
            string GetHotKeyHelpText(string hotKeyName, string localizationKey)
            {
                return string.Format(LocalizationManager.GetValue(localizationKey), _hotKeysServiceManager.GetRegisteredKeyCaption(hotKeyName));
            }

            var configuration = _hotKeysServiceManager.Configuration;
            Model.AddChatItem(LocalizationManager.GetValue("Str.Hotkeys.GeneralHelp"), TextTypes.Info);
            Model.AddChatItem(GetHotKeyHelpText(nameof(configuration.SettingVisibilityKey), "Str.Hotkeys.SettingsShowHelp"), TextTypes.Info);
            Model.AddChatItem($"截图翻译：{_hotKeysServiceManager.GetRegisteredKeyCaption(nameof(configuration.OnceTranslateKey))}，拖动框选后松开鼠标。", TextTypes.Info);
            Model.AddChatItem("可手动撤回译文，或切换到其他应用后再截图。框选时按 Esc 取消。", TextTypes.Info);
            Model.AddChatItem($"撤回译文 / 开始框选：{_hotKeysServiceManager.GetRegisteredKeyCaption(nameof(configuration.TranslationStateKey))}", TextTypes.Info);
        }
    }
}
