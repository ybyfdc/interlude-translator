using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using SharpDX.XInput;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Translumo.Configuration;
using Translumo.Dialog;
using Translumo.HotKeys;
using Translumo.Infrastructure.Constants;
using Translumo.Infrastructure.Language;
using Translumo.Infrastructure.MachineLearning;
using Translumo.Infrastructure.Python;
using Translumo.MVVM.Models;
using Translumo.MVVM.ViewModels;
using Translumo.OCR;
using Translumo.OCR.Configuration;
using Translumo.Processing;
using Translumo.Processing.Configuration;
using Translumo.Processing.Interfaces;
using Translumo.Processing.TextProcessing;
using Translumo.Services;
using Translumo.Translation;
using Translumo.Translation.Configuration;
using Translumo.TTS;
using Translumo.Update;
using Translumo.Utils;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace Translumo
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private readonly ServiceProvider _serviceProvider;
        private readonly ILogger _logger;
        private readonly HashSet<string> _reportedErrors = new HashSet<string>();
        private Mutex _instanceMutex;
        private bool _ownsMutex;
        private bool _diagnostic;
        private EventWaitHandle _showRequest;
        private RegisteredWaitHandle _showWait;
        public bool IsExiting { get; private set; }
        public static void Quit() { if (Current is App app) app.IsExiting = true; Current.Shutdown(); }

        public App()
        {
            Log.Logger = CreateLogger();

            ServiceCollection services = new ServiceCollection();
            ConfigureServices(services);
            this._serviceProvider = services.BuildServiceProvider();
            this._logger = _serviceProvider.GetService<ILogger<App>>();

            this.DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += CurrentDomainOnUnhandledException;
        }

        private void CheckIfPathsIsASCII()
        {
            string pythonPath = Global.PythonPath;

            // Extract non-English characters (non-ASCII)
            string nonAscii = new string(pythonPath.Where(c => c > 127).ToArray());

            if (!string.IsNullOrEmpty(nonAscii))
            {
                // Show native Win32 dialog
                NativeDialog.ShowError(
                    $"Translumo folder is in a path with non-English letters: \"{nonAscii}\"\n" +
                    "Please move Translumo folder to a simple path like C:\\Translumo",
                    "Move Translumo Folder");

                // Stop the app
                Environment.Exit(1);
            }
        }

        private void CurrentDomainOnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            var exception = e.ExceptionObject as Exception;
            _logger.LogCritical(exception, "Unhandled app exception");
            ShowUnhandledException(exception);
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            _logger.LogCritical(e.Exception, "Unhandled app exception");
            e.Handled = true;
            ShowUnhandledException(e.Exception);
        }

        private void ShowUnhandledException(Exception exception)
        {
            try
            {
                var message = exception?.Message ?? string.Empty;
                if (!_reportedErrors.Add(message))
                {
                    return;
                }

                var template = LocalizationManager.GetValue("Str.UnhandledError", true) ?? "Unexpected error: {0}";
                MessageBox.Show(string.Format(template, message), "幕间译", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to report unhandled exception");
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            IsExiting = true;
            base.OnExit(e);
            _showWait?.Unregister(null);
            _showRequest?.Dispose();
            if (_ownsMutex) _instanceMutex.ReleaseMutex();
            _instanceMutex?.Dispose();
            if (_diagnostic || !_ownsMutex) return;
            ThemeManager.StopFollowingSystemTheme();

            var configurationStorage = _serviceProvider.GetService<ConfigurationStorage>();
            configurationStorage.SaveConfiguration();
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var renderPreview = e.Args.Contains("--render-preview");
            var replayOverlay = e.Args.Contains("--replay-overlay");
            var memoryDiagnostic = e.Args.Contains("--diagnose-memory");
            _diagnostic = e.Args.Contains("--diagnose") || renderPreview || replayOverlay || memoryDiagnostic;
            if (!_diagnostic)
            {
                _instanceMutex = new Mutex(true, "Local\\TranslumoSnapshot.Instance", out var created);
                _ownsMutex = created;
                if (!created)
                {
                    try { using var signal = EventWaitHandle.OpenExisting("Local\\TranslumoSnapshot.Show"); signal.Set(); } catch (WaitHandleCannotBeOpenedException) { }
                    Quit();
                    return;
                }
            }

            // 第一版使用 Windows OCR、不依赖 Python/EasyOCR，
            // 且当前源码放在含中文的"测试"目录下，故临时跳过 ASCII 路径检查。
            // CheckIfPathsIsASCII();

            ThemeManager.StartFollowingSystemTheme();

            var configurationStorage = _serviceProvider.GetService<ConfigurationStorage>();
            configurationStorage.LoadConfiguration();
            if (_diagnostic)
            {
                if (renderPreview)
                {
                    LocalizationManager.ChangeAppCulture(new CultureInfo("zh-CN"));
                    await InterfacePreviewRenderer.RunAsync(_serviceProvider);
                }
                else if (replayOverlay) OverlayReplayRunner.Run(e.Args);
                else if (memoryDiagnostic) await MemoryDiagnosticRunner.RunAsync(_serviceProvider, e.Args);
                else await DiagnosticRunner.RunAsync(_serviceProvider);
                Quit();
                return;
            }

            var systemConfiguration = _serviceProvider.GetService<SystemConfiguration>();
            LocalizationManager.ChangeAppCulture(new CultureInfo(systemConfiguration.ApplicationCulture));

            var chatViewModel = _serviceProvider.GetService<ChatWindowViewModel>();
            var dialogService = _serviceProvider.GetService<DialogService>();
            _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\TranslumoSnapshot.Show");
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest,
                (_, __) => Dispatcher.BeginInvoke(new Action(() => chatViewModel.ShowHideChatCommand.Execute(null))), null, Timeout.Infinite, false);
            await dialogService.ShowWindowAsync(chatViewModel);

            _serviceProvider.RegisterUIInputController();
        }

        private void ConfigureServices(ServiceCollection services)
        {
            services.AddLogging(builder => builder.AddSerilog(/*Log.Logger,*/ dispose: true));

            services.AddScoped<SettingsViewModel>();
            services.AddScoped<AppearanceSettingsViewModel>();
            services.AddScoped<HotkeysSettingsViewModel>();
            services.AddScoped<LanguagesSettingsViewModel>();
            services.AddScoped<OcrSettingsViewModel>();

            var chatWindowConfiguration = ChatWindowConfiguration.Default;
            services.AddSingleton<OcrGeneralConfiguration>(OcrGeneralConfiguration.Default);
            services.AddSingleton<TranslationConfiguration>(TranslationConfiguration.Default);
            services.AddSingleton<TtsConfiguration>(TtsConfiguration.Default);
            services.AddSingleton<ChatWindowConfiguration>(chatWindowConfiguration);
            services.AddSingleton<HotKeysConfiguration>(HotKeysConfiguration.Default);
            services.AddSingleton<SystemConfiguration>(SystemConfiguration.Default);
            services.AddSingleton<TextProcessingConfiguration>(chatWindowConfiguration.TextProcessing);

            var chatMediatorInstance = new ChatUITextMediator();
            services.AddSingleton<IChatTextMediator, ChatUITextMediator>(provider => chatMediatorInstance);
            services.AddSingleton<ChatUITextMediator>(chatMediatorInstance);
            services.AddSingleton<Services.AnkiService>();
            services.AddSingleton<ChatWindowViewModel>();
            services.AddSingleton<ChatWindowModel>();
            services.AddSingleton<HotKeysServiceManager>();
            services.AddSingleton<ScreenCaptureConfiguration>();
            services.AddSingleton<DialogService>();
            services.AddSingleton<LanguageService>();
            services.AddSingleton<TextDetectionProvider>();
            services.AddSingleton<TextValidityPredictor>();
            services.AddSingleton<IControllerService, GamepadService>();
            services.AddSingleton<IControllerInputProvider, ControllerInputProvider>();
            services.AddSingleton<ObservablePipe<Keystroke>>(new ObservablePipe<Keystroke>(Application.Current.Dispatcher));
            services.AddSingleton<UpdateManager>();
            services.AddSingleton<IReleasesClient, GithubApiClient>(provider => new GithubApiClient("ramjke", "Translumo"));
            services.AddSingleton<ICapturerFactory, ScreenCapturerFactory>();
            services.AddSingleton<IOverlayRenderer, OverlayRenderer>();
            services.AddSingleton<PythonEngineWrapper>();

            services.AddTransient<IProcessingService, TranslationProcessingService>();
            services.AddTransient<OcrEnginesFactory>();
            services.AddTransient<TranslatorFactory>();
            services.AddTransient<TextResultCacheService>();
            services.AddTransient<IPredictor<InputTextPrediction, OutputTextPrediction>, MlPredictor<InputTextPrediction, OutputTextPrediction>>();
            services.AddTransient<LanguageDescriptorFactory>();
            services.AddTransient<TtsFactory>();


            services.AddConfigurationStorage();
        }

        private Logger CreateLogger()
        {
            var configuration = new LoggerConfiguration()
                .Enrich.FromLogContext()
                .MinimumLevel.Verbose()
                .WriteTo.File(Path.Combine(AppContext.BaseDirectory, "Logs", "log.txt"), LogEventLevel.Warning, rollingInterval: RollingInterval.Day, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}", retainedFileCountLimit: 10);

#if DEBUG
            configuration = configuration.WriteTo.File(Path.Combine(AppContext.BaseDirectory, "Logs", "trace.txt"), LogEventLevel.Verbose, rollingInterval: RollingInterval.Day, outputTemplate: "{Timestamp:HH:mm:ss.fff} [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}");
#endif

            return configuration.CreateLogger();
        }

    }

    public static class NativeDialog
    {
        private const int MB_OK = 0x0;
        private const int MB_ICONERROR = 0x10;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

        public static void ShowError(string message, string title = "Error")
        {
            // hWnd = IntPtr.Zero means no owner window
            MessageBoxW(IntPtr.Zero, message, title, MB_OK | MB_ICONERROR);
        }
    }
}
