using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Translumo.MVVM.ViewModels;
using Translumo.MVVM.Views;

namespace Translumo.Services
{
    // Render the real WPF controls without showing or interacting with desktop windows.
    internal static class InterfacePreviewRenderer
    {
        internal static async Task RunAsync(IServiceProvider services)
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "UI-previews");
            Directory.CreateDirectory(directory);
            try
            {
                var main = new ChatWindowView { DataContext = services.GetRequiredService<ChatWindowViewModel>() };
                await RenderAsync(main, Path.Combine(directory, "main.png"));
                if (main.FindName("TrayWidget") is Translumo.Controls.TrayControl tray)
                {
                    var menu = tray.MenuForPreview;
                    menu.DataContext = tray;
                    menu.ApplyTemplate();
                    menu.Measure(new Size(340, 600));
                    menu.Arrange(new Rect(0, 0, menu.DesiredSize.Width, menu.DesiredSize.Height));
                    menu.UpdateLayout();
                    await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                    var preview = new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    preview.Render(menu);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(preview));
                    using var menuFile = File.Create(Path.Combine(directory, "tray.png")); png.Save(menuFile);
                }
                using var scope = services.CreateScope();
                var vm = scope.ServiceProvider.GetRequiredService<SettingsViewModel>();
                var settings = new SettingsView { DataContext = vm };
                if (settings.FindName("SnMenu") is ListBox navigation) navigation.SelectedIndex = 0;
                await RenderAsync(settings, Path.Combine(directory, "settings.png"));
                await File.WriteAllTextAsync(Path.Combine(directory, "result.txt"), "Main and settings controls rendered successfully.");
                main.Close();
                settings.Close();
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(directory, "result.txt"), ex.ToString());
            }
        }

        private static async Task RenderAsync(Window window, string path)
        {
            var root = (FrameworkElement)window.Content;
            root.Width = window.Width;
            root.Height = window.Height;
            root.Measure(new Size(window.Width, window.Height));
            root.Arrange(new Rect(0, 0, window.Width, window.Height));
            root.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            root.UpdateLayout();
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            var bitmap = new RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(path);
            encoder.Save(file);
        }
    }
}
