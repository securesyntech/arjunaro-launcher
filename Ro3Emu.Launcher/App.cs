using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using Ro3Emu.Patcher;

namespace Ro3Emu.Launcher;

public class App : Application
{
	private Mutex? _singleInstance;
	private EventWaitHandle? _showSignal;
	private const string ShowEventName = "Local\\Ro3Emu.Launcher.Show";

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		_singleInstance = new Mutex(initiallyOwned: true, "Local\\Ro3Emu.Launcher", out var createdNew);
		if (!createdNew)
		{
			// Already running (a second click on the shortcut): bring that window forward instead of vanishing.
			try
			{
				using var show = EventWaitHandle.OpenExisting(ShowEventName);
				show.Set();
			}
			catch { }
			Shutdown();
			return;
		}
		_showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
		var listener = new Thread(() =>
		{
			while (_showSignal.WaitOne())
			{
				Dispatcher.BeginInvoke(() =>
				{
					if (MainWindow == null) return;
					if (MainWindow.WindowState == WindowState.Minimized) MainWindow.WindowState = WindowState.Normal;
					MainWindow.Show();
					MainWindow.Activate();
					MainWindow.Topmost = true;   // a brief nudge so Windows lets it come in front
					MainWindow.Topmost = false;
					MainWindow.Focus();
				});
			}
		}) { IsBackground = true, Name = "single-instance" };
		listener.Start();
		string text = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Ro3Launcher.exe");
		SelfUpdate.DeleteLeftovers(text);
		LauncherConfig config = LauncherConfig.Load(Path.Combine(Path.GetDirectoryName(text), "launcher.json"));
		Strings.Configure(config.Language, config.ServerName);
		MainWindow = new MainWindow(config, text);
		MainWindow.Show();
	}

	protected override void OnExit(ExitEventArgs e)
	{
		_singleInstance?.Dispose();
		base.OnExit(e);
	}

	[STAThread]
	[DebuggerNonUserCode]
	[GeneratedCode("PresentationBuildTasks", "10.0.13.0")]
	public static void Main()
	{
		new App().Run();
	}
}
