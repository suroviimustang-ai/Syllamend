using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SyllamendStudio;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--verify-compact", var checks])
            return OfflineChecks.Run(Path.GetFullPath(checks), compact: true).GetAwaiter().GetResult();
        if (args is ["--verify-offline", var output])
            return OfflineChecks.Run(Path.GetFullPath(output)).GetAwaiter().GetResult();
        if (args is ["--verify-core", var folder])
            return Checks.Run(Path.GetFullPath(folder)).GetAwaiter().GetResult();
        if (args is ["--verify-chain", var examples])
            return ChainChecks.Run(Path.GetFullPath(examples)).GetAwaiter().GetResult();
        if (args is ["--verify-tools", var inputs])
            return ChainChecks.Analysis(Path.GetFullPath(inputs)).GetAwaiter().GetResult();
        int code = AppBuilder.Configure<StudioApp>().UsePlatformDetect().WithInterFont()
            .StartWithClassicDesktopLifetime(args);
        return Studio.ExitCode != 0 ? Studio.ExitCode : code;
    }
}

internal sealed class StudioApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
        Resources["SystemAccentColor"] = Color.Parse("#65E2CE");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new Studio(desktop.Args ?? []);
        base.OnFrameworkInitializationCompleted();
    }
}
