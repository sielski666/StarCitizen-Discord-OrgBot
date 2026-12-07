using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OrgBot.Overlay.Client;
using OrgBot.Overlay.ViewModels;

namespace OrgBot.Overlay;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settings = OverlaySettings.Load();
            var vm = new MainViewModel(settings);
            desktop.MainWindow = new MainWindow(vm, settings);
            desktop.ShutdownRequested += (_, _) => vm.Shutdown();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
