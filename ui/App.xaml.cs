using System;
using System.Threading;
using Microsoft.UI.Xaml;

namespace MiRemote;

public partial class App : Application
{
    private Window? window;
    private Mutex? instance;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        instance = new Mutex(true, @"Local\MiRemote2_Settings", out bool first);
        if (!first)
        {
            if(EventWaitHandle.TryOpenExisting(@"Local\MiRemote2_Show",out var show)){
                using(show)show.Set();
            }
            Exit();
            return;
        }
        window = new MainWindow();
        window.Activate();
    }
}
