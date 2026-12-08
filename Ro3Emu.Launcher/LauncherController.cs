using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Ro3Emu.Launcher.Auth;
using Ro3Emu.Patcher;

namespace Ro3Emu.Launcher;

public sealed class LauncherController : IDisposable
{
	private sealed class SpeedMeter
	{
		private readonly Stopwatch _clock = Stopwatch.StartNew();

		private readonly Queue<(double At, long Bytes)> _samples = new Queue<(double, long)>();

		public (double Rate, double Eta) Sample(long done, long total)
		{
			double totalSeconds = _clock.Elapsed.TotalSeconds;
			_samples.Enqueue((totalSeconds, done));
			while (_samples.Count > 2 && totalSeconds - _samples.Peek().At > 5.0)
			{
				_samples.Dequeue();
			}
			(double, long) tuple = _samples.Peek();
			double num = totalSeconds - tuple.Item1;
			if (num < 1.0)
			{
				return (Rate: 0.0, Eta: 0.0);
			}
			double num2 = (double)(done - tuple.Item2) / num;
			if (!(num2 <= 0.0))
			{
				return (Rate: num2, Eta: (double)(total - done) / num2);
			}
			return (Rate: 0.0, Eta: 0.0);
		}
	}

	private readonly LauncherConfig _config;

	private readonly string _exePath;

	private readonly Action<object> _post;

	private readonly Func<string, string?> _pickFolder;

	private readonly Action _minimize;

	private readonly UserSettings _settings = UserSettings.Load();

	private readonly RepositoryClient _repo;

	private readonly HttpClient _http = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(5L)
	};

	private readonly string _version = typeof(LauncherController).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

	private readonly CancellationTokenSource _life = new CancellationTokenSource();

	private InstallLayout _layout;

	private ChannelInfo? _channel;

	private LocalState? _installed;

	private string _phase = "checking";

	private CancellationTokenSource? _work;

	private bool _started;

	private string? _sdkToken;

	private string? _sdkAccount;
	private bool _registrationEnabled = true;
	private readonly TunnelManager _tunnels;

	public LauncherController(LauncherConfig config, string exePath, Action<object> post, Func<string, string?> pickFolder, Action minimize)
	{
		//IL_00a6: Unknown result type (might be due to invalid IL or missing references)
		//IL_00b0: Expected Obj, but got Unknown
		//IL_00c7: Unknown result type (might be due to invalid IL or missing references)
		//IL_00d1: Expected Obj, but got Unknown
		_config = config;
		_tunnels = new TunnelManager(config.Tunnels);
		_exePath = exePath;
		_post = post;
		_pickFolder = pickFolder;
		_minimize = minimize;
		// An invalid "repository" must not crash the start: the launcher opens and CheckAsync reports it.
		_repo = new RepositoryClient(config.RepositoryUri ?? new Uri(LauncherConfig.DefaultRepository), (HttpMessageHandler)null);
		_layout = new InstallLayout(_settings.ClientDirectory ?? FindDefaultClientDirectory(exePath), (string)null);
	}

	private static string FindDefaultClientDirectory(string exePath)
	{
		string? detected = GameOrchestrator.DetectGameDirectory(Path.GetDirectoryName(exePath));
		if (!string.IsNullOrEmpty(detected) && GameOrchestrator.IsValidGameDir(detected))
		{
			return detected;
		}
		string directoryName = Path.GetDirectoryName(exePath) ?? "";
		if (File.Exists(Path.Combine(directoryName, "ro3.exe")))
		{
			return directoryName;
		}
		string pRoo = Path.Combine(directoryName, "ROO_PC");
		if (File.Exists(Path.Combine(pRoo, "ro3.exe")))
		{
			return pRoo;
		}
		string pParentRoo = Path.Combine(directoryName, "..", "ROO_PC");
		if (File.Exists(Path.Combine(pParentRoo, "ro3.exe")))
		{
			return Path.GetFullPath(pParentRoo);
		}
		string text = Path.Combine(directoryName, "Client", "Ragnarok3");
		if (File.Exists(Path.Combine(text, "ro3.exe")))
		{
			return text;
		}
		string text2 = Path.Combine(directoryName, "Ragnarok3");
		if (File.Exists(Path.Combine(text2, "ro3.exe")))
		{
			return text2;
		}
		string text3 = Path.Combine(directoryName, "Client");
		if (File.Exists(Path.Combine(text3, "ro3.exe")))
		{
			return text3;
		}
		string text4 = Path.GetDirectoryName(directoryName) ?? "";
		if (File.Exists(Path.Combine(text4, "ro3.exe")))
		{
			return text4;
		}
		string text5 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "RO3Emu-win-x64");
		if (File.Exists(Path.Combine(text5, "ro3.exe")))
		{
			return text5;
		}
		return directoryName;
	}

	public async Task HandleMessageAsync(JsonElement message)
	{
		string text = (message.TryGetProperty("cmd", out var value) ? value.GetString() : null);
		if (text == null)
		{
			return;
		}
		switch (text)
		{
		case "auth_register_local":
		{
			string text9 = (message.TryGetProperty("username", out var value11) ? value11.GetString() : null);
			string text10 = (message.TryGetProperty("password", out var value12) ? value12.GetString() : null);
			string email = (message.TryGetProperty("email", out var value13) ? value13.GetString() : null);
			string confirm = (message.TryGetProperty("confirmPassword", out var value14) ? value14.GetString() : null);
			AuthResult authResult7 = await RegisterAsync(text9 ?? "", text10 ?? "", email, confirm, ReadRemember(message));
			_post(new
			{
				type = "auth_result",
				success = authResult7.Success,
				message = authResult7.Message,
				username = authResult7.Username
			});
			break;
		}
		case "auth_login_local":
		{
			string text5 = (message.TryGetProperty("username", out var value7) ? value7.GetString() : null);
			string text6 = (message.TryGetProperty("password", out var value8) ? value8.GetString() : null);
			AuthResult authResult5 = await LoginAsync(text5 ?? "", text6 ?? "", ReadRemember(message));
			_post(new
			{
				type = "auth_result",
				success = authResult5.Success,
				message = authResult5.Message,
				username = authResult5.Username
			});
			if (_pendingEmailAccount != null)
			{
				_post(new { type = "auth_need_email", username = _pendingEmailAccount });
			}
			break;
		}
		case "auth_add_email":
		{
			string? newEmail = message.TryGetProperty("email", out var emailProp) ? emailProp.GetString() : null;
			AuthResult added = await AddEmailAsync(newEmail ?? "");
			_post(new
			{
				type = "auth_result",
				success = added.Success,
				message = added.Message,
				username = added.Username
			});
			break;
		}
		case "openHelp":
		{
			string? target = (message.TryGetProperty("which", out var w) ? w.GetString() : null) == "forgot"
				? (_config.ForgotPasswordUrl ?? _config.SupportUrl)
				: _config.SupportUrl;
			if (LauncherConfig.TryParseHttpUrl(target ?? _config.Website, out Uri? helpUri))
			{
				try { Process.Start(new ProcessStartInfo(helpUri!.AbsoluteUri) { UseShellExecute = true }); } catch { }
			}
			break;
		}
		case "saveDiagnostics":
			await SaveDiagnosticsAsync();
			break;
		case "auth_verify_email":
		{
			string text7 = (message.TryGetProperty("username", out var value9) ? value9.GetString() : null);
			string text8 = (message.TryGetProperty("code", out var value10) ? value10.GetString() : null);
			AuthResult authResult6 = await VerifyEmailAsync(text7 ?? "", text8 ?? "");
			_post(new
			{
				type = "auth_result",
				success = authResult6.Success,
				message = authResult6.Message,
				username = authResult6.Username
			});
			break;
		}
		case "auth_request_reset":
		{
			AuthResult authResult4 = await AuthDb.RequestPasswordResetAsync((message.TryGetProperty("email", out var value6) ? value6.GetString() : null) ?? "");
			_post(new
			{
				type = "auth_result",
				success = authResult4.Success,
				message = authResult4.Message,
				username = authResult4.Username
			});
			break;
		}
		case "auth_reset_password":
		{
			object obj = (message.TryGetProperty("username", out var value2) ? value2.GetString() : null);
			string text2 = (message.TryGetProperty("code", out var value3) ? value3.GetString() : null);
			string text3 = (message.TryGetProperty("password", out var value4) ? value4.GetString() : null);
			string text4 = (message.TryGetProperty("confirmPassword", out var value5) ? value5.GetString() : null);
			if (obj == null)
			{
				obj = "";
			}
			AuthResult authResult3 = await AuthDb.ResetPasswordAsync((string)obj, text2 ?? "", text3 ?? "", text4 ?? "");
			_post(new
			{
				type = "auth_result",
				success = authResult3.Success,
				message = authResult3.Message,
				username = authResult3.Username
			});
			break;
		}
		case "auth_google":
		{
			_post(new
			{
				type = "auth_status",
				status = "waiting",
				message = "Abriendo Google en tu navegador..."
			});
			AuthResult authResult2 = await OAuthHelper.StartGoogleAuthAsync(_life.Token);
			_post(new
			{
				type = "auth_result",
				success = authResult2.Success,
				message = authResult2.Message,
				username = authResult2.Username,
				provider = "google"
			});
			break;
		}
		case "auth_microsoft":
		{
			_post(new
			{
				type = "auth_status",
				status = "waiting",
				message = "Abriendo Microsoft en tu navegador..."
			});
			AuthResult authResult = await OAuthHelper.StartMicrosoftAuthAsync(_life.Token);
			_post(new
			{
				type = "auth_result",
				success = authResult.Success,
				message = authResult.Message,
				username = authResult.Username,
				provider = "microsoft"
			});
			break;
		}
		case "auth_switch_account":
		{
			_sdkToken = null;
			_sdkAccount = null;
			SessionStore.Clear();
			_post(new
			{
				type = "auth_current",
				username = (string?)null
			});
			break;
		}
		case "auth_get_registration_status":
			await CheckRegistrationStatusAsync();
			break;
		case "language":
		{
			if (message.TryGetProperty("lang", out var langProp))
			{
				Strings.SetLanguage(langProp.GetString());
			}
			break;
		}
		case "auth_get_last":
			await PostInitialAuthAsync();
			break;
		case "openUrl":
		{
			if (message.TryGetProperty("url", out var urlProp) && urlProp.GetString() is string u)
			{
				if (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
				{
					try
					{
						Process.Start(new ProcessStartInfo(uri.AbsoluteUri)
						{
							UseShellExecute = true
						});
					}
					catch
					{
					}
				}
			}
			break;
		}
		default:
			await HandleAsync(text);
			break;
		}
	}

	public async Task HandleAsync(string cmd)
	{
		switch (cmd)
		{
		case "ready":
			PostSettings();
			if (!_started)
			{
				_started = true;
				_ = StartTunnelsAndPingAsync();
				_ = LoadNewsAsync();
				_ = InitializeSessionAsync();
				_ = CheckRegistrationStatusAsync();
				_ = CheckLauncherUpdateAsync();
			}
			else if (_launcherRelease != null)
			{
				PostLauncherUpdate("available");
			}
			await CheckAsync();
			break;
		case "launcherUpdate":
			await InstallLauncherUpdateAsync();
			break;
		case "primary":
		{
			if (_work != null)
			{
				break;
			}
			string phase = _phase;
			if (_launcherRelease is { Mandatory: true } && (phase == "ready" || phase == "running"))
			{
				// This launcher is too old for the server: update it before playing.
				await InstallLauncherUpdateAsync();
				break;
			}
			if (phase == "ready" || phase == "running")
			{
				await PlayAsync();
				break;
			}
			if (_phase == "install" && !File.Exists(Path.Combine(_layout.GameDirectory, "ro3.exe")))
			{
				await InstallGameAsync();
				break;
			}
			bool flag;
			switch (_phase)
			{
			case "install":
			case "update":
			case "repair":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				await UpdateAsync(_phase == "repair");
			}
			else
			{
				await CheckAsync();
			}
			break;
		}
		case "repair":
			// Check every game file against Genesis' release and get what is missing, changed or out of date.
			if (_work == null)
			{
				await UpdateAsync(true);
			}
			break;
		case "pause":
			_work?.Cancel();
			break;
		case "changeDir":
			await ChangeDirectoryAsync();
			break;
		case "openDir":
			if (Directory.Exists(_layout.GameDirectory))
			{
				Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _layout.GameDirectory + "\"")
				{
					UseShellExecute = true
				});
			}
			break;
		}
	}

	private void PostSettings()
	{
		_post(new
		{
			type = "settings",
			dir = _layout.GameDirectory,
			launcher = _version
		});
	}

	private async Task InitializeSessionAsync()
	{
		try
		{
			await AuthDb.InitializeAsync().ConfigureAwait(false);
			// No auto-login: only the remembered account name is pre-filled; the player types the password.
			PostCurrentAccount();
		}
		catch (Exception ex)
		{
			Trace("InitializeSessionAsync error: " + ex.Message);
		}
	}

	private Task PostInitialAuthAsync()
	{
		PostCurrentAccount();
		return Task.CompletedTask;
	}

	/// <summary>
	/// Tells the UI who is signed in this session; otherwise sends the remembered account (if any)
	/// so the login form can pre-fill it, without treating it as signed in.
	/// </summary>
	private void PostCurrentAccount()
	{
		if (!string.IsNullOrEmpty(_sdkAccount))
		{
			_post(new
			{
				type = "auth_current",
				username = _sdkAccount,
				loggedIn = true,
				remembered = (string?)null
			});
			return;
		}
		_post(new
		{
			type = "auth_current",
			username = (string?)null,
			loggedIn = false,
			remembered = SessionStore.Load()
		});
	}

	private static bool ReadRemember(JsonElement message)
	{
		return message.TryGetProperty("remember", out var value) && value.ValueKind == JsonValueKind.True;
	}

	private static void RememberAccount(string account, bool remember)
	{
		if (remember)
		{
			SessionStore.Save(account);
		}
		else
		{
			SessionStore.Clear();
		}
	}

	// ---------- account service (sign-up with e-mail) ----------
	private static readonly System.Text.RegularExpressions.Regex AccountNameRx = new("^[A-Za-z0-9_]{4,24}$");
	private static readonly System.Text.RegularExpressions.Regex EmailRx = new(@"^[^\s@]+@[^\s@]+\.[A-Za-z]{2,}$");

	// A sign-in whose account still has no e-mail: held until the player adds one (memory only, never written).
	private string? _pendingEmailAccount;
	private string? _pendingEmailPassword;
	private string? _pendingEmailToken;
	private bool _pendingEmailRemember;

	private static bool StrongPassword(string p) =>
		p.Length >= 8 && p.Any(char.IsLetter) && p.Any(char.IsDigit);

	/// <summary>POSTs JSON to the account service. Returns (status, error message, parsed body); status 0 = unreachable.</summary>
	private async Task<(int Status, string? Error, JsonElement Body)> AccountApiAsync(string route, object payload)
	{
		if (!LauncherConfig.TryParseHttpUrl(_config.AccountApi, out Uri? baseUri))
		{
			return (0, null, default);
		}
		try
		{
			using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
			using var cts = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
			cts.CancelAfter(TimeSpan.FromSeconds(20));
			using HttpClient http = new HttpClient();
			using HttpResponseMessage resp = await http.PostAsync(new Uri(baseUri!, route), content, cts.Token);
			string text = await resp.Content.ReadAsStringAsync(cts.Token);
			JsonElement body = default;
			string? error = null;
			try
			{
				body = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text).RootElement.Clone();
				if (body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var e)) error = e.GetString();
			}
			catch { }
			return ((int)resp.StatusCode, error, body);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !_life.IsCancellationRequested)
		{
			Trace($"Account service {route} unreachable: {ex.Message}");
			return (0, null, default);
		}
	}

	/// <summary>After the game server accepted the password: is there an e-mail on the account? (unknown counts as yes)</summary>
	private async Task<bool> AccountNeedsEmailAsync(string account, string password)
	{
		var (status, _, body) = await AccountApiAsync("check", new { account, password });
		return status == 200 && body.ValueKind == JsonValueKind.Object
			&& body.TryGetProperty("hasEmail", out var has) && has.ValueKind == JsonValueKind.False;
	}

	private async Task<AuthResult> AddEmailAsync(string email)
	{
		email = (email ?? "").Trim();
		if (_pendingEmailAccount == null || _pendingEmailPassword == null)
		{
			return new AuthResult(Success: false, Strings.Get("login.missing"), null);
		}
		if (!EmailRx.IsMatch(email))
		{
			return new AuthResult(Success: false, Strings.Get("reg.email.invalid"), _pendingEmailAccount);
		}
		var (status, error, _) = await AccountApiAsync("email", new { account = _pendingEmailAccount, password = _pendingEmailPassword, email });
		if (status != 200)
		{
			return new AuthResult(Success: false, error ?? Strings.Get("account.api.unreachable"), _pendingEmailAccount);
		}
		string account = _pendingEmailAccount;
		_sdkToken = _pendingEmailToken;
		_sdkAccount = account;
		RememberAccount(account, _pendingEmailRemember);
		_ = AuthDb.RecordLoginAsync(account);
		_pendingEmailAccount = _pendingEmailPassword = _pendingEmailToken = null;
		Trace($"E-mail added for {account}; signed in.");
		return new AuthResult(Success: true, Strings.Get("email.saved", account), account);
	}

	private async Task<AuthResult> LoginAsync(string identity, string password, bool remember)
	{
		_pendingEmailAccount = _pendingEmailPassword = _pendingEmailToken = null;
		if (string.IsNullOrWhiteSpace(identity) || string.IsNullOrWhiteSpace(password))
		{
			return new AuthResult(Success: false, Strings.Get("login.missing"), identity);
		}

		identity = identity.Trim();

		string? server = _config.ServerBaseUrl;
		if (server == null)
		{
			return new AuthResult(Success: false, _config.ServerError!, identity);
		}

		foreach (string ep in new[] { server + "/sdk/login" })
		{
			try
			{
				using FormUrlEncodedContent form = new FormUrlEncodedContent(new[]
				{
					new KeyValuePair<string, string>("identity", identity),
					new KeyValuePair<string, string>("credential", password)
				});

				using HttpResponseMessage response = await _http.PostAsync(ep, form, _life.Token);
				if (response.IsSuccessStatusCode)
				{
					string body = await response.Content.ReadAsStringAsync(_life.Token);
					using JsonDocument doc = JsonDocument.Parse(body);
					int code = doc.RootElement.TryGetProperty("code", out var codeVal) ? codeVal.GetInt32() : -1;

					if (code == 0)
					{
						string? token = null;
						if (doc.RootElement.TryGetProperty("data", out var dataVal) &&
							dataVal.TryGetProperty("token", out var tokVal))
						{
							token = tokVal.GetString();
						}

						if (await AccountNeedsEmailAsync(identity, password))
						{
							// right password, but no e-mail on the account yet: ask for one before signing in
							_pendingEmailAccount = identity;
							_pendingEmailPassword = password;
							_pendingEmailToken = token;
							_pendingEmailRemember = remember;
							Trace($"Sign-in for {identity} needs an e-mail first.");
							return new AuthResult(Success: false, Strings.Get("login.email.needed"), identity);
						}
						_sdkToken = token;
						_sdkAccount = identity;
						RememberAccount(identity, remember);
						_ = AuthDb.RecordLoginAsync(identity);
						Trace($"Sign-in succeeded for {identity} via {ep}");
						return new AuthResult(Success: true, Strings.Get("login.welcome", identity), identity);
					}
					else if (code == 401)
					{
						return new AuthResult(Success: false, Strings.Get("login.invalid"), identity);
					}
					else if (code == 403)
					{
						return new AuthResult(Success: false, Strings.Get("login.forbidden"), identity);
					}
				}
			}
			catch (Exception ex) when (!(ex is OperationCanceledException))
			{
				Trace($"Sign-in failed at {ep}: {ex.Message}");
			}
		}

		// Fallback offline a AuthDb local
		try
		{
			AuthResult local = await AuthDb.VerifyLocalAsync(identity, password);
			if (local.Success && local.Username != null)
			{
				_sdkAccount = local.Username;
				RememberAccount(local.Username, remember);
				Trace($"Offline local sign-in for {local.Username}");
				return new AuthResult(Success: true, Strings.Get("login.offline", local.Username), local.Username);
			}
		}
		catch { }

		return new AuthResult(Success: false, Strings.Get("login.unreachable"), identity);
	}

	private async Task<AuthResult> RegisterAsync(string username, string password, string? email, string? confirm, bool remember)
	{
		if (!_registrationEnabled)
		{
			return new AuthResult(Success: false, Strings.Get("reg.disabled"), username);
		}

		username = (username ?? "").Trim();
		password = password ?? "";

		if (string.IsNullOrWhiteSpace(username))
		{
			return new AuthResult(Success: false, Strings.Get("reg.user.missing"), username);
		}
		if (!AccountNameRx.IsMatch(username))
		{
			return new AuthResult(Success: false, Strings.Get("reg.user.length"), username);
		}
		if (!StrongPassword(password))
		{
			return new AuthResult(Success: false, Strings.Get("reg.pass.length"), username);
		}
		if (password != confirm)
		{
			return new AuthResult(Success: false, Strings.Get("reg.pass.mismatch"), username);
		}

		if (LauncherConfig.TryParseHttpUrl(_config.AccountApi, out _))
		{
			// Sign-up through the account service: the e-mail is required and kept on the server.
			email = (email ?? "").Trim();
			if (!EmailRx.IsMatch(email))
			{
				return new AuthResult(Success: false, Strings.Get("reg.email.invalid"), username);
			}
			var (status, error, _) = await AccountApiAsync("register", new { account = username, email, password });
			if (status != 200)
			{
				return new AuthResult(Success: false, error ?? Strings.Get("account.api.unreachable"), username);
			}
			Trace($"Registration succeeded for {username} via the account service.");
			AuthResult signIn = await LoginAsync(username, password, remember);
			return signIn.Success
				? new AuthResult(Success: true, Strings.Get("reg.ok", username), username)
				: signIn;
		}

		string? server = _config.ServerBaseUrl;
		if (server == null)
		{
			return new AuthResult(Success: false, _config.ServerError!, username);
		}

		foreach (string ep in new[] { server + "/sdk/login" })
		{
			try
			{
				var pairs = new List<KeyValuePair<string, string>>
				{
					new KeyValuePair<string, string>("identity", username),
					new KeyValuePair<string, string>("credential", password)
				};
				if (!string.IsNullOrEmpty(email))
				{
					pairs.Add(new KeyValuePair<string, string>("email", email));
				}

				using FormUrlEncodedContent form = new FormUrlEncodedContent(pairs);
				using HttpResponseMessage response = await _http.PostAsync(ep, form, _life.Token);
				if (response.IsSuccessStatusCode)
				{
					string body = await response.Content.ReadAsStringAsync(_life.Token);
					using JsonDocument doc = JsonDocument.Parse(body);
					int code = doc.RootElement.TryGetProperty("code", out var codeVal) ? codeVal.GetInt32() : -1;

					if (code == 0)
					{
						string? token = null;
						if (doc.RootElement.TryGetProperty("data", out var dataVal) &&
							dataVal.TryGetProperty("token", out var tokVal))
						{
							token = tokVal.GetString();
						}

						_sdkToken = token;
						_sdkAccount = username;
						RememberAccount(username, remember);
						_ = AuthDb.RecordLoginAsync(username);
						try
						{
							_ = AuthDb.RegisterLocalAsync(username, password, email, confirm);
						}
						catch { }

						Trace($"Registration succeeded for {username} via {ep}");
						return new AuthResult(Success: true, Strings.Get("reg.ok", username), username);
					}
					else if (code == 409)
					{
						return new AuthResult(Success: false, Strings.Get("reg.conflict", username), username);
					}
					else if (code == 401)
					{
						return new AuthResult(Success: false, Strings.Get("reg.exists", username), username);
					}
					else if (code == 403)
					{
						return new AuthResult(Success: false, Strings.Get("reg.disabled.short"), username);
					}
				}
			}
			catch (Exception ex) when (!(ex is OperationCanceledException))
			{
				Trace($"Registration failed at {ep}: {ex.Message}");
			}
		}

		return new AuthResult(Success: false, Strings.Get("reg.unreachable"), username);
	}

	private async Task<AuthResult> VerifyEmailAsync(string username, string code)
	{
		string? text = _config.ServerBaseUrl;
		if (!string.IsNullOrEmpty(text))
		{
			try
			{
				using StringContent payload = new StringContent(JsonSerializer.Serialize(new { username, code }), Encoding.UTF8, MediaTypeHeaderValue.Parse("application/json"));
				using HttpResponseMessage response = await _http.PostAsync(text + "/api/auth/verify", payload, _life.Token);
				using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_life.Token));
				int num = (jsonDocument.RootElement.TryGetProperty("code", out var value) ? value.GetInt32() : (-1));
				string message = (jsonDocument.RootElement.TryGetProperty("message", out var value2) ? (value2.GetString() ?? "") : "");
				string username2 = (jsonDocument.RootElement.TryGetProperty("username", out var value3) ? (value3.GetString() ?? username) : username);
				return new AuthResult(num == 0, message, username2);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException))
			{
			}
		}
		return await AuthDb.VerifyEmailAsync(username, code);
	}

	private async Task FetchSdkTokenAsync(string username, string password)
	{
		_ = 1;
		try
		{
			string? text = _config.ServerBaseUrl;
			if (string.IsNullOrEmpty(text))
			{
				return;
			}
			using MultipartFormDataContent form = new MultipartFormDataContent
			{
				{
					new StringContent(username),
					"identity"
				},
				{
					new StringContent(password),
					"credential"
				}
			};
			using HttpResponseMessage response = await _http.PostAsync(text + "/sdk/login", form, _life.Token);
			if (!response.IsSuccessStatusCode)
			{
				return;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_life.Token));
			if (jsonDocument.RootElement.TryGetProperty("code", out var value) && value.GetInt32() == 0 && jsonDocument.RootElement.TryGetProperty("data", out var value2) && value2.TryGetProperty("token", out var value3))
			{
				_sdkToken = value3.GetString();
				_sdkAccount = username;
			}
		}
		catch (Exception)
		{
		}
	}

	private void PostState(string phase, string? message = null)
	{
		_phase = phase;
		Action<object> post = _post;
		LocalState? installed = _installed;
		// The game comes from Genesis through RO3Emu, so a game folder with ro3.exe counts as installed (enables Repair).
		string? installed2 = installed?.Version ?? (GameOrchestrator.IsValidGameDir(_layout.GameDirectory) ? _version : null);
		ChannelInfo? channel = _channel;
		post(new
		{
			type = "state",
			phase = phase,
			installed = installed2,
			remote = ((channel != null) ? channel.Version : null),
			message = message
		});
	}

	private void Trace(string message)
	{
		try
		{
			File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "launcher.log"), $"[{DateTime.Now:HH:mm:ss}] {message}\n");
		}
		catch
		{
		}
	}

	private async Task CheckAsync()
	{
		if (_config.RepositoryError is { } repositoryError)
		{
			Trace(repositoryError);
			PostState("error", repositoryError);
			return;
		}

		bool hasExe = File.Exists(Path.Combine(_layout.GameDirectory, "ro3.exe"));
		if (!hasExe)
		{
			string? detected = GameOrchestrator.DetectGameDirectory(Path.GetDirectoryName(_exePath));
			if (!string.IsNullOrEmpty(detected) && GameOrchestrator.IsValidGameDir(detected))
			{
				_layout = new InstallLayout(detected, (string?)null);
				_settings.ClientDirectory = detected;
				_settings.Save();
				PostSettings();
				hasExe = true;
			}
		}

		if (File.Exists(PendingMarker))
		{
			// An install or update was stopped part-way: continue it before playing.
			PostState(hasExe ? "update" : "install", Strings.Get("state.paused"));
			if (!hasExe)
			{
				_resumeInstallDir = _layout.GameDirectory;
			}
			return;
		}

		_installed = new Updater(_layout, _repo).LoadState();
		if (hasExe || _installed != null)
		{
			PostState("ready", Strings.Get("state.ready"));
		}
		else
		{
			PostState("install", Strings.Get("state.noclient"));
			return;
		}

		try
		{
			using CancellationTokenSource timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(2L));
			using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(_life.Token, timeoutCts.Token);
			Updater updater = new Updater(_layout, _repo);
			UpdateCheck check = await updater.CheckAsync(_config.Channel, linked.Token);
			_channel = check.Channel;
			_installed = check.Installed;
			LauncherRelease launcher = _channel.Launcher;
			if (launcher != null && SelfUpdate.IsNewer(launcher.Version, _version))
			{
				PostState("checking", "Actualizando el lanzador a " + launcher.Version + "…");
				if (await SelfUpdate.ApplyAsync(_repo, launcher, _version, _exePath, linked.Token))
				{
					SelfUpdate.Restart(_exePath, "");
					((DispatcherObject)Application.Current).Dispatcher.Invoke((Action)(() =>
					{
						Application.Current.Shutdown();
					}));
					return;
				}
			}
			if (check.Installed == null)
			{
				bool flag = File.Exists(Path.Combine(_layout.GameDirectory, "ro3.exe"));
				if (flag)
				{
					PostState("ready", Strings.Get("state.ready"));
				}
				else
				{
					PostState("install", Strings.Get("state.noclient"));
				}
				return;
			}
			if (check.UpdateRequired)
			{
				PostState("update", Strings.Get("state.update", _channel.Version));
				return;
			}
			List<string> list = updater.QuickVerify(check.Installed, Path.GetFileName(_exePath));
			if (list != null && list.Count > 0)
			{
				PostState("repair", Strings.Get("state.repair", list.Count));
			}
			else
			{
				PostState("ready");
			}
		}
		catch (Exception ex)
		{
			Trace("CheckAsync fallback: " + ex.Message);
			bool flag2 = (_installed != null) | hasExe;
			PostState(flag2 ? "ready" : "install", flag2 ? Strings.Get("state.ready") : Strings.Get("state.noclient"));
		}
	}

	// Set when an install was paused in this session, so pressing Install again continues into the same folder.
	private string? _resumeInstallDir;

	// A newer launcher found in the repository's version.json (null when this one is current).
	private LauncherUpdater.Release? _launcherRelease;
	private bool _launcherUpdating;

	private async Task CheckLauncherUpdateAsync()
	{
		if (_config.RepositoryUri is not { } repo)
		{
			return;
		}
		try
		{
			await Task.Delay(1500, _life.Token);
			_launcherRelease = await new LauncherUpdater(repo).CheckAsync(_version, _life.Token);
			if (_launcherRelease != null)
			{
				Trace($"Launcher update available: {_version} -> {_launcherRelease.Version} (mandatory={_launcherRelease.Mandatory}).");
				PostLauncherUpdate("available");
			}
		}
		catch (OperationCanceledException) { }
		catch (Exception ex)
		{
			Trace("Launcher update check skipped: " + ex.Message);
		}
	}

	private void PostLauncherUpdate(string state, long done = 0, long total = 0, string? error = null)
	{
		_post(new
		{
			type = "launcherUpdate",
			state = state,
			version = _launcherRelease?.Version,
			current = _version,
			notes = _launcherRelease?.Notes,
			mandatory = _launcherRelease?.Mandatory ?? false,
			done = done,
			total = total,
			error = error
		});
	}

	private async Task InstallLauncherUpdateAsync()
	{
		if (_launcherRelease == null || _launcherUpdating || _config.RepositoryUri is not { } repo)
		{
			return;
		}
		if (_work != null)
		{
			// A game download is running: pause it first so nothing is cut half-way.
			_work.Cancel();
		}
		_launcherUpdating = true;
		try
		{
			var updater = new LauncherUpdater(repo);
			PostLauncherUpdate("downloading");
			string file = await updater.DownloadAsync(_launcherRelease, (d, t) => PostLauncherUpdate("downloading", d, t), _life.Token);
			Trace($"Launcher update {_launcherRelease.Version} downloaded and verified; starting the installer.");
			PostLauncherUpdate("installing");
			LauncherUpdater.RunInstaller(file);
			await Task.Delay(800);
			((DispatcherObject)Application.Current).Dispatcher.Invoke(() => Application.Current.Shutdown());
		}
		catch (Exception ex)
		{
			Trace("Launcher update failed: " + ex);
			_launcherUpdating = false;
			PostLauncherUpdate("error", error: Strings.Get("launcher.update.error", ex.Message));
		}
	}

	private const long InstallSpaceNeeded = 30L * 1024 * 1024 * 1024;

	/// <summary>Where Install puts the game without asking: C:\Games\ArjunaRO on the Windows drive. Every PC has it,
	/// a normal user may create folders at its root, and players can find it easily.</summary>
	internal static string DefaultInstallDir()
	{
		string root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
		return Path.Combine(root, "Games", "ArjunaRO");
	}

	private static bool HasRoomFor(string dir, out string driveName)
	{
		driveName = "";
		try
		{
			DriveInfo drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!);
			driveName = drive.Name;
			return drive.AvailableFreeSpace >= InstallSpaceNeeded;
		}
		catch
		{
			return true; // cannot tell: let RO3Emu try
		}
	}

	/// <summary>Only when the Windows drive is full: let the player choose another drive or folder.</summary>
	private async Task<string?> PickInstallFolderAsync()
	{
		string? picked = _pickFolder(Strings.Get("state.install.pick"));
		if (picked == null)
		{
			return null;
		}
		string? existing = new[] { picked, Path.Combine(picked, "ROO_PC"), Path.Combine(picked, "Ragnarok3"), Path.Combine(picked, "ArjunaRO") }
			.FirstOrDefault(GameOrchestrator.IsValidGameDir);
		if (existing != null)
		{
			UseGameDirectory(existing);
			await CheckAsync();
			return "";
		}
		// An empty folder is used as it is; anything else (a drive, Documents...) gets an ArjunaRO folder inside.
		bool empty = !Directory.Exists(picked) || !Directory.EnumerateFileSystemEntries(picked).Any();
		return empty ? picked : Path.Combine(picked, "ArjunaRO");
	}

	/// <summary>No game yet: one click installs it to C:\Games\ArjunaRO (RO3Emu downloads it from Genesis' update
	/// servers). A folder chooser appears only when that drive lacks the space.</summary>
	private async Task InstallGameAsync()
	{
		if (_work != null)
		{
			return;
		}
		string? target = _resumeInstallDir;
		if (target == null)
		{
			target = DefaultInstallDir();
			if (GameOrchestrator.IsValidGameDir(target))
			{
				// a finished game is already there (an earlier install): use it
				UseGameDirectory(target);
				await CheckAsync();
				return;
			}
			if (!HasRoomFor(target, out string drive))
			{
				Trace($"Not enough room on {drive} for the default install folder; asking the player for another one.");
				PostState("install", Strings.Get("state.install.space.pick", drive, 30));
				target = await PickInstallFolderAsync();
				if (target == null)
				{
					PostState("install", Strings.Get("state.install.space", drive, 30));
					return;
				}
				if (target.Length == 0)
				{
					return; // the chosen folder already had the game
				}
			}
		}

		if (!HasRoomFor(target, out string targetDrive))
		{
			_resumeInstallDir = null;
			PostState("install", Strings.Get("state.install.space", targetDrive, 30));
			return;
		}

		Directory.CreateDirectory(target);
		UseGameDirectory(target);
		_resumeInstallDir = target;
		Trace($"Installing the game into '{target}' with RO3Emu.");
		if (await RunGameJobAsync("install"))
		{
			_resumeInstallDir = null;
			await CheckAsync();
			if (_phase == "ready")
			{
				PostState("ready", Strings.Get("state.installed"));
			}
		}
	}

	// ---------- server online / maintenance, checked before Play ----------
	private bool? _serverOnline;          // from the ping loop (null: not known yet)
	private string? _maintenanceMessage;  // from statusUrl's "maintenance" flag (null: open)
	private bool _pcWarned;               // the PC warning is shown once per session

	private async Task RefreshMaintenanceAsync()
	{
		if (!LauncherConfig.TryParseHttpUrl(_config.StatusUrl, out Uri? statusUri))
		{
			return;
		}
		try
		{
			using HttpResponseMessage resp = await _http.GetAsync(statusUri!.AbsoluteUri + (statusUri.Query.Length > 0 ? "&" : "?") + "t=" + DateTime.UtcNow.Ticks, _life.Token);
			if (!resp.IsSuccessStatusCode) return;
			using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(_life.Token));
			bool on = doc.RootElement.TryGetProperty("maintenance", out var m) && m.ValueKind == JsonValueKind.True;
			string? text = doc.RootElement.TryGetProperty("maintenance_message", out var mm) ? mm.GetString() : null;
			_maintenanceMessage = on ? (string.IsNullOrWhiteSpace(text) ? Strings.Get("server.maintenance") : text) : null;
		}
		catch { }
	}

	/// <summary>Null when the player may start the game; otherwise why not (maintenance, server offline).</summary>
	private string? PlayBlockedReason()
	{
		if (_maintenanceMessage != null) return _maintenanceMessage;
		if (_serverOnline == false) return Strings.Get("server.offline");
		return null;
	}

	private async Task SaveDiagnosticsAsync()
	{
		try
		{
			string baseDir = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory;
			string path = await Task.Run(() => SystemCheck.WriteDiagnostics(baseDir, _layout.GameDirectory, _config.ServerName));
			Trace("Diagnostics written to " + path);
			try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); } catch { }
			_post(new { type = "toast", message = Strings.Get("diag.saved", Path.GetFileName(path)) });
		}
		catch (Exception ex)
		{
			_post(new { type = "toast", message = Strings.Get("diag.error", ex.Message), error = true });
		}
	}

	private string PendingMarker => Path.Combine(_layout.GameDirectory, "launcher-download.pending");

	private void UseGameDirectory(string dir)
	{
		_layout = new InstallLayout(dir, (string?)null);
		_settings.ClientDirectory = dir;
		_settings.Save();
		PostSettings();
	}

	// True when the game files were checked and brought up to date; false when it stopped first (paused or failed).
	private async Task<bool> UpdateAsync(bool verifyAll)
	{
		_ = verifyAll; // RO3Emu always compares every file with Genesis' release
		bool ok = await RunGameJobAsync(GameOrchestrator.IsValidGameDir(_layout.GameDirectory) ? "update" : "install");
		if (ok)
		{
			await CheckAsync();
			if (_phase == "ready")
			{
				PostState("ready", Strings.Get("state.updated"));
			}
		}
		return ok;
	}

	/// <summary>Runs RO3Emu.exe install|update on the game folder, posting progress to the UI. Pause cancels it.</summary>
	private async Task<bool> RunGameJobAsync(string verb)
	{
		string baseDir = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory;
		string? ro3emu = GameOrchestrator.FindRO3Emu(baseDir);
		if (ro3emu == null)
		{
			PostState("error", Strings.Get("game.noro3emu"));
			return false;
		}
		Directory.CreateDirectory(_layout.GameDirectory);
		// Until RO3Emu finishes, the folder may hold ro3.exe without the rest of the game: mark it so a restart
		// offers to continue instead of trying to play a half-installed game.
		try { File.WriteAllText(PendingMarker, verb + " started " + DateTime.Now.ToString("s")); } catch { }
		_work = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
		PostState("updating");
		SpeedMeter meter = new SpeedMeter();
		string meterStage = "";
		try
		{
			string? err = await GameInstaller.RunAsync(ro3emu, verb, _layout.GameDirectory, p =>
			{
				if (p.Stage != meterStage)
				{
					// each phase (downloading, installing files) gets its own speed and time-left estimate
					meter = new SpeedMeter();
					meterStage = p.Stage;
				}
				(double rate, double eta) = (p.Stage == "downloading" || p.Stage == "assembling" || p.Stage == "verifying") && p.Total > 0 ? meter.Sample(p.Done, p.Total) : (0.0, 0.0);
				_post(new
				{
					type = "progress",
					stage = p.Stage,
					done = p.Done,
					total = p.Total,
					rate = rate,
					eta = eta
				});
			}, line => Trace("[RO3Emu " + verb + "] " + line), _work.Token);
			_work.Dispose();
			_work = null;
			if (err != null)
			{
				Trace($"RO3Emu {verb} failed: {err}");
				PostState("error", err);
				return false;
			}
			try { File.Delete(PendingMarker); } catch { }
			return true;
		}
		catch (OperationCanceledException)
		{
			_work?.Dispose();
			_work = null;
			PostState(GameOrchestrator.IsValidGameDir(_layout.GameDirectory) ? "update" : "install", Strings.Get("state.paused"));
			return false;
		}
		catch (Exception ex2)
		{
			_work?.Dispose();
			_work = null;
			Trace($"RO3Emu {verb} error: {ex2}");
			PostState("error", ex2.Message);
			return false;
		}
	}

	private async Task PlayAsync()
	{
		string gameDir = _layout.GameDirectory;
		Trace($"PlayAsync started with folder: '{gameDir}'");
		if (PlayBlockedReason() is { } blocked)
		{
			// maintenance or offline: say so instead of starting a game that cannot connect
			Trace("Play held: " + blocked);
			PostState("ready", blocked);
			return;
		}
		if (!_pcWarned)
		{
			string? pcWarning = await Task.Run(SystemCheck.PlayWarning);
			if (pcWarning != null)
			{
				// shown once: the next press of Play starts the game anyway
				_pcWarned = true;
				Trace("PC check: " + pcWarning);
				PostState("ready", pcWarning + " " + Strings.Get("pc.continue"));
				return;
			}
			_pcWarned = true;
		}
		if (!GameOrchestrator.IsValidGameDir(gameDir))
		{
			string? detected = GameOrchestrator.DetectGameDirectory(Path.GetDirectoryName(_exePath));
			if (!string.IsNullOrEmpty(detected) && GameOrchestrator.IsValidGameDir(detected))
			{
				gameDir = detected;
				_layout = new InstallLayout(gameDir, (string?)null);
				_settings.ClientDirectory = gameDir;
				_settings.Save();
				PostSettings();
			}
			else
			{
				Trace("ro3.exe not found automatically, opening the folder picker...");
				await ChangeDirectoryAsync();
				gameDir = _layout.GameDirectory;
				if (!GameOrchestrator.IsValidGameDir(gameDir))
				{
					PostState("install", Strings.Get("state.pickdir"));
					return;
				}
			}
		}

		if (_config.ServerError is { } serverError)
		{
			Trace(serverError);
			PostState("error", serverError);
			return;
		}

		string baseDir = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory;

		if (_tunnels.HasTunnels && !_tunnels.IsConnected)
		{
			PostState("launching", Strings.Get("state.tunnels.check"));
			bool tunnelOk = await _tunnels.StartTunnelsAsync(baseDir, _life.Token, msg => PostState("launching", msg));
			if (!tunnelOk)
			{
				Trace("The tunnels could not connect.");
				PostState("error", Strings.Get("state.tunnels.fail"));
				return;
			}
		}

		PostState("launching", Strings.Get("state.patching"));
		// The name only pre-fills the game's own login screen (players sign in once, in the game; no password or
		// session is handed over), so the name remembered on this PC ("Remember me") is fine when nobody signed in.
		string? accountToUse = _sdkAccount ?? SessionStore.Load();
		Trace($"Calling JoinAndLaunchAsync with gameDir='{gameDir}', account='{accountToUse}'...");
		Task<string?> Join() => GameOrchestrator.JoinAndLaunchAsync(gameDir, _config.ServerBaseUrl, baseDir, accountToUse, msg => PostState("launching", msg), _config.PurchaseUrl);
		// RO3Emu.exe join only exits about a minute after the game window is up, so minimizing after Join() left the
		// launcher sitting on top of the game. Step aside as soon as the game shows its window instead.
		using var gameWatch = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
		_ = MinimizeWhenGameWindowAppearsAsync(gameWatch.Token);
		string? err = await Join();
		gameWatch.Cancel();
		if (err != null && GameOrchestrator.LastJoinNeedsOfficialFiles)
		{
			// A DLL is already patched and there is no original to patch from: restore the official files, patch once more.
			Trace("RO3Emu found no original DLL to patch from; repairing the game files and patching again.");
			PostState("launching", Strings.Get("state.repair.retry"));
			if (!await UpdateAsync(true))
			{
				if (_phase == "ready")
				{
					PostState("error", err);
				}
				return;
			}
			PostState("launching", Strings.Get("state.patching"));
			err = await Join();
		}
		if (err != null)
		{
			Trace($"JoinAndLaunchAsync returned an error: {err}");
			PostState("error", err);
			return;
		}

		Trace("Game started.");
		PostState("running", Strings.Get("state.running"));
		_minimize();

		_ = Task.Run(async () =>
		{
			await GameOrchestrator.MonitorGameProcessAsync(() =>
			{
				Trace("ro3.exe process ended.");
				PostState("ready", Strings.Get("state.closed"));
			}, _life.Token);
		});
	}
	private async Task MinimizeWhenGameWindowAppearsAsync(CancellationToken ct)
	{
		try
		{
			for (int i = 0; i < 240 && !ct.IsCancellationRequested; i++) // up to 2 minutes
			{
				foreach (Process p in Process.GetProcessesByName("ro3"))
				{
					using (p)
					{
						p.Refresh();
						if (p.MainWindowHandle != IntPtr.Zero)
						{
							Trace("Game window is up; minimizing the launcher.");
							_minimize();
							return;
						}
					}
				}
				await Task.Delay(500, ct);
			}
		}
		catch (OperationCanceledException) { }
		catch (Exception ex)
		{
			Trace($"Watching for the game window failed: {ex.Message}");
		}
	}

	private async Task StartTunnelsAndPingAsync()
	{
		string baseDir = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory;
		Trace("Starting the Cloudflare tunnels...");
		try
		{
			bool ok = await _tunnels.StartTunnelsAsync(baseDir, _life.Token, msg => Trace($"tunnel: {msg}"));
			if (ok) Trace("Tunnels active and connected.");
		}
		catch (Exception ex)
		{
			Trace($"Could not start the tunnels: {ex.Message}");
		}
		_ = PingLoopAsync();
	}

	private async Task RestoreOfficialAsync()
	{
		PostState("repair", Strings.Get("state.restoring"));
		string baseDir = Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory;
		string? err = await GameOrchestrator.RestoreOfficialAsync(_layout.GameDirectory, baseDir, msg => PostState("repair", msg));
		if (err == null)
		{
			PostState("ready", Strings.Get("state.restored"));
		}
		else
		{
			PostState("error", Strings.Get("state.restore.error", err));
		}
	}


	private async Task<string?> FetchLaunchCodeAsync(string? token)
	{
		if (string.IsNullOrEmpty(token))
		{
			return null;
		}
		string? server = _config.ServerBaseUrl;
		if (string.IsNullOrEmpty(server))
		{
			return null;
		}
		try
		{
			using StringContent payload = new StringContent(JsonSerializer.Serialize(new { token }), Encoding.UTF8, MediaTypeHeaderValue.Parse("application/json"));
			using HttpResponseMessage response = await _http.PostAsync(server + "/api/auth/launchcode", payload, _life.Token);
			Trace($"launchcode: {(int)response.StatusCode} from {server}");
			if (!response.IsSuccessStatusCode)
			{
				return null;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(await response.Content.ReadAsStringAsync(_life.Token));
			if (jsonDocument.RootElement.TryGetProperty("code", out var value) && value.GetInt32() == 0 && jsonDocument.RootElement.TryGetProperty("data", out var value2) && value2.TryGetProperty("launch_code", out var value3))
			{
				return value3.GetString();
			}
			Trace("launchcode: body code != 0");
		}
		catch (Exception ex)
		{
			Trace("launchcode failed: " + ex.GetType().Name + ": " + ex.Message);
		}
		return null;
	}

	private async Task ChangeDirectoryAsync()
	{
		if (_work != null)
		{
			return;
		}
		string text = _pickFolder("Game folder (an existing ROO_PC folder or an empty one)");
		if (text != null)
		{
			string? found = new[] { text, Path.Combine(text, "ROO_PC"), Path.Combine(text, "Ragnarok3") }
				.FirstOrDefault(GameOrchestrator.IsValidGameDir);
			if (found != null)
			{
				text = found;
			}
			else if (Directory.EnumerateFileSystemEntries(text).Any() && !File.Exists(Path.Combine(text, "launcher-download.pending")))
			{
				text = Path.Combine(text, "Ragnarok3");
			}
			_resumeInstallDir = null;
			_settings.ClientDirectory = text;
			_settings.Save();
			_layout = new InstallLayout(text, (string)null);
			_installed = null;
			PostSettings();
			await CheckAsync();
		}
	}

	private async Task CheckRegistrationStatusAsync()
	{
		if (!LauncherConfig.TryParseHttpUrl(_config.StatusUrl, out Uri? statusUri))
		{
			PostRegistrationStatus();
			return;
		}

		foreach (string ep in new[] { statusUri!.AbsoluteUri })
		{
			try
			{
				using HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, ep);
				req.Headers.Add("User-Agent", "Ro3Launcher");
				using HttpResponseMessage resp = await _http.SendAsync(req, _life.Token);
				if (resp.IsSuccessStatusCode)
				{
					string json = await resp.Content.ReadAsStringAsync(_life.Token);
					using JsonDocument doc = JsonDocument.Parse(json);
					bool enabled = true;
					if (doc.RootElement.TryGetProperty("enabled", out var prop))
					{
						enabled = prop.GetBoolean();
					}
					else if (doc.RootElement.TryGetProperty("registration_enabled", out var prop2))
					{
						enabled = prop2.GetBoolean();
					}

					if (_registrationEnabled != enabled)
					{
						_registrationEnabled = enabled;
						Trace($"Registration status updated: enabled={_registrationEnabled}");
					}

					PostRegistrationStatus();
					return;
				}
			}
			catch { }
		}

		PostRegistrationStatus();
	}

	private void PostRegistrationStatus()
	{
		_post(new
		{
			type = "registration_status",
			enabled = _registrationEnabled,
			message = _registrationEnabled
				? Strings.Get("reg.available")
				: Strings.Get("reg.disabled")
		});
	}

	private async Task PingLoopAsync()
	{
		string? server = _config.ServerBaseUrl;
		if (server == null)
		{
			return;
		}
		while (!_life.IsCancellationRequested)
		{
			bool online = false;
			int? players = null;
			try
			{
				using HttpResponseMessage status = await _http.GetAsync(server + "/ro3emu/status", _life.Token);
				if (status.IsSuccessStatusCode)
				{
					online = true;
					using JsonDocument jsonDocument = JsonDocument.Parse(await status.Content.ReadAsStringAsync(_life.Token));
					if (jsonDocument.RootElement.TryGetProperty("players", out var value))
					{
						players = value.GetInt32();
					}
				}
				else
				{
					using HttpResponseMessage httpResponseMessage = await _http.GetAsync(server + "/ro3emu/gate-key.pem", _life.Token);
					online = httpResponseMessage.IsSuccessStatusCode;
				}
			}
			catch (Exception)
			{
			}
			if (_life.IsCancellationRequested)
			{
				break;
			}
			_serverOnline = online;
			await RefreshMaintenanceAsync();
			_post(new
			{
				type = "server",
				online = online,
				players = players
			});
			_ = CheckRegistrationStatusAsync();
			try
			{
				await Task.Delay(TimeSpan.FromSeconds(30L), _life.Token);
			}
			catch (TaskCanceledException)
			{
				break;
			}
		}
	}

	private async Task LoadNewsAsync()
	{
		string[] candidateUrls = LauncherConfig.TryParseHttpUrl(_config.Repository, out Uri? repo)
			? [new Uri(repo!, "news.json").AbsoluteUri]
			: [];

		foreach (string url in candidateUrls)
		{
			try
			{
				using HttpResponseMessage res = await _http.GetAsync(url, _life.Token);
				if (res.IsSuccessStatusCode)
				{
					string json = await res.Content.ReadAsStringAsync(_life.Token);
					using JsonDocument doc = JsonDocument.Parse(json);
					if (doc.RootElement.TryGetProperty("items", out var items))
					{
						_post(new
						{
							type = "news",
							items = items.Clone()
						});
						return;
					}
				}
			}
			catch { }
		}

		try
		{
			string localNews = Path.Combine(Path.GetDirectoryName(_exePath) ?? AppContext.BaseDirectory, "news.json");
			if (File.Exists(localNews))
			{
				using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(localNews));
				if (doc.RootElement.TryGetProperty("items", out var items))
				{
					_post(new
					{
						type = "news",
						items = items.Clone()
					});
					return;
				}
			}
		}
		catch { }

		try
		{
			using Stream? stream = typeof(LauncherController).Assembly.GetManifestResourceStream("news.json");
			if (stream != null)
			{
				using JsonDocument doc = JsonDocument.Parse(stream);
				if (doc.RootElement.TryGetProperty("items", out var items))
				{
					_post(new
					{
						type = "news",
						items = items.Clone()
					});
					return;
				}
			}
		}
		catch { }

		try
		{
			byte[]? array = await _repo.TryGetBytesAsync("news.json", _life.Token);
			if (array != null)
			{
				using JsonDocument jsonDocument = JsonDocument.Parse((ReadOnlyMemory<byte>)array, default(JsonDocumentOptions));
				if (jsonDocument.RootElement.TryGetProperty("items", out var value))
				{
					_post(new
					{
						type = "news",
						items = value.Clone()
					});
				}
			}
		}
		catch { }
	}

	public void Dispose()
	{
		_life.Cancel();
		_work?.Cancel();
		_tunnels.Dispose();
	}
}
