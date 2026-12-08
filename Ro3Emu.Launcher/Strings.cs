using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ro3Emu.Launcher;

/// <summary>
/// Player-facing text of the host (messages posted to the UI, dialogs, e-mails). English and Spanish,
/// selected by launcher.json "language" and switched at runtime when the player changes the UI language.
/// <c>{server}</c> expands to launcher.json "serverName"; <c>{0}</c>, <c>{1}</c> are the caller's arguments.
/// </summary>
public static class Strings
{
	public const string DefaultLanguage = "en";

	private static volatile string _language = DefaultLanguage;
	private static volatile string _serverName = "RO3 Server";

	public static string Language => _language;

	public static string ServerName => _serverName;

	/// <summary>Maps any language tag to a supported one: "es", "es-AR" -> "es"; everything else -> "en".</summary>
	public static string Normalize(string? language)
	{
		string l = (language ?? "").Trim().ToLowerInvariant();
		if (l.StartsWith("es")) return "es";
		if (l.StartsWith("ms") || l.StartsWith("may")) return "ms";
		if (l == "id" || l.StartsWith("id-") || l.StartsWith("ind")) return "id";
		return DefaultLanguage;
	}

	public static void Configure(string? language, string? serverName)
	{
		_language = Normalize(language);
		if (!string.IsNullOrWhiteSpace(serverName))
		{
			_serverName = serverName.Trim();
		}
	}

	public static void SetLanguage(string? language)
	{
		_language = Normalize(language);
	}

	public static string Get(string key, params object[] args)
	{
		if (!Table.TryGetValue(key, out var pair))
		{
			return key;
		}
		string? sea = _language == "ms" ? (StringsSea.Ms.TryGetValue(key, out var m) ? m : null)
			: _language == "id" ? (StringsSea.Id.TryGetValue(key, out var i) ? i : null) : null;
		string text = (sea ?? (_language == "es" ? pair.Es : pair.En)).Replace("{server}", _serverName);
		return args.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, args);
	}

	public static IReadOnlyDictionary<string, (string En, string Es)> All => Table;

	private static readonly Dictionary<string, (string En, string Es)> Table = new()
	{
		// configuration
		["config.server.invalid"] = ("launcher.json \"server\" must be an absolute http(s) URL such as https://game.example.com:5380 (current value: \"{0}\").", "El campo \"server\" de launcher.json debe ser una URL http(s) absoluta, por ejemplo https://game.example.com:5380 (valor actual: \"{0}\")."),
		["config.purchaseUrl.invalid"] = ("launcher.json \"purchaseUrl\" must be an absolute http(s) URL such as https://example.com/donate, or be left out (current value: \"{0}\").", "El campo \"purchaseUrl\" de launcher.json debe ser una URL http(s) absoluta, por ejemplo https://example.com/donate, o no estar (valor actual: \"{0}\")."),
		["config.repository.invalid"] = ("launcher.json \"repository\" must be an absolute http(s) URL such as https://patch.example.com/ (current value: \"{0}\").", "El campo \"repository\" de launcher.json debe ser una URL http(s) absoluta, por ejemplo https://patch.example.com/ (valor actual: \"{0}\")."),
		["config.tunnel.invalid"] = ("launcher.json \"tunnels\" has an invalid entry (hostname \"{0}\", port {1}).", "launcher.json \"tunnels\" tiene una entrada inválida (hostname \"{0}\", puerto {1})."),

		// sign in
		["login.missing"] = ("Please enter your username and password.", "Por favor ingresa usuario y contraseña."),
		["login.welcome"] = ("Welcome to {server}, {0}!", "¡Bienvenido a {server}, {0}!"),
		["login.invalid"] = ("Account not found or wrong password.", "Usuario no encontrado o contraseña incorrecta."),
		["login.forbidden"] = ("Access denied or account locked.", "Acceso no permitido o cuenta bloqueada."),
		["login.offline"] = ("Signed in offline as {0}.", "Sesión iniciada sin conexión como {0}."),
		["login.unreachable"] = ("Could not reach the {server} server. Check your internet connection.", "No se pudo conectar al servidor de {server}. Verifica tu conexión a internet."),

		// registration
		["reg.available"] = ("Registration available", "Registro disponible"),
		["reg.disabled"] = ("Account creation is temporarily disabled by the administrator.", "La creación de cuentas está temporalmente deshabilitada por el administrador."),
		["reg.disabled.short"] = ("Account registration is temporarily disabled.", "El registro de cuentas está temporalmente deshabilitado."),
		["reg.user.missing"] = ("Please enter a username.", "Por favor ingresa un nombre de usuario."),
		["reg.user.length"] = ("Account name: 4-24 letters, digits or _.", "Nombre de cuenta: 4-24 letras, números o _."),
		["reg.pass.length"] = ("Password: at least 8 characters, with letters and numbers.", "Contraseña: al menos 8 caracteres, con letras y números."),
		["reg.pass.mismatch"] = ("The passwords do not match.", "Las contraseñas no coinciden."),
		["reg.ok"] = ("Account '{0}' created! You can play now.", "¡Cuenta '{0}' creada con éxito! Ya puedes jugar."),
		["reg.conflict"] = ("The username '{0}' is already taken by another player.", "El nombre de usuario '{0}' ya está registrado por otro jugador."),
		["reg.exists"] = ("The username '{0}' already exists or registration is not allowed.", "El nombre de usuario '{0}' ya existe o no se permite el registro."),
		["reg.unreachable"] = ("Could not reach the registration server. Check your internet connection.", "No se pudo conectar al servidor de registro. Verifica tu conexión a internet."),

		// launcher state messages
		["state.ready"] = ("Ready to play!", "¡Listo para jugar!"),
		["state.install.space.pick"] = ("Drive {0} has less than {1} GB free. Choose another drive or folder for the game.", "La unidad {0} tiene menos de {1} GB libres. Elige otra unidad o carpeta para el juego."),
		["state.noclient"] = ("Game not found. Click Install to download it (23 GB) to C:\\Games\\ArjunaRO.", "Ragnarok 3 aún no está en este PC. Haz clic en Instalar y elige una carpeta: el juego (unos 23 GB) se descarga de los servidores oficiales. ¿Ya lo tienes? Elige su carpeta (la que tiene ro3.exe)."),
		["state.install.pick"] = ("Choose where to install Ragnarok 3 (about 30 GB free needed), or the folder that already has ro3.exe", "Elige dónde instalar Ragnarok 3 (se necesitan unos 30 GB libres) o la carpeta que ya tiene ro3.exe"),
		["state.install.space"] = ("Not enough free space on {0}: about {1} GB is needed. Choose another drive.", "No hay espacio suficiente en {0}: se necesitan unos {1} GB. Elige otra unidad."),
		["state.paused"] = ("Paused. Downloaded parts are kept; continue any time.", "Pausado. Los archivos descargados se conservan; continúa en cualquier momento."),
		["state.installed"] = ("Ragnarok 3 is installed. Ready to play!", "Ragnarok 3 está instalado. ¡Listo para jugar!"),
		["state.updated"] = ("The game files are checked and up to date.", "Los archivos del juego están verificados y al día."),
		["reg.email.invalid"] = ("Please enter a valid e-mail address. It is used to recover your account.", "Introduce un e-mail válido. Sirve para recuperar tu cuenta."),
		["login.email.needed"] = ("One more step: add an e-mail address to your account to keep it safe, then you can play.", "Un paso más: añade un e-mail a tu cuenta para protegerla y podrás jugar."),
		["email.saved"] = ("E-mail saved. Welcome, {0}!", "E-mail guardado. ¡Bienvenido, {0}!"),
		["account.api.unreachable"] = ("Could not reach the account service. Check your connection and try again.", "No se pudo conectar con el servicio de cuentas. Revisa tu conexión e inténtalo de nuevo."),
		["server.maintenance"] = ("The server is under maintenance. Please check the news and try again soon.", "El servidor está en mantenimiento. Revisa las noticias e inténtalo pronto."),
		["server.offline"] = ("The server is offline right now. Please check the news or Discord and try again soon.", "El servidor no está disponible ahora. Revisa las noticias o Discord e inténtalo pronto."),
		["pc.continue"] = ("Press Play again to start anyway.", "Pulsa Jugar otra vez para iniciar igualmente."),
		["pc.nodx11"] = ("Your graphics card or driver does not support DirectX 11, which Ragnarok 3 needs. Update your graphics driver; the game may not start.", "Tu tarjeta gráfica o su driver no admite DirectX 11, que Ragnarok 3 necesita. Actualiza el driver; puede que el juego no arranque."),
		["pc.lowram"] = ("This PC has {0} GB of memory; Ragnarok 3 needs about 8 GB. The game may be slow or close. Close other programs before playing.", "Este PC tiene {0} GB de memoria; Ragnarok 3 necesita unos 8 GB. El juego puede ir lento o cerrarse. Cierra otros programas antes de jugar."),
		["diag.saved"] = ("Diagnostics saved to your Desktop: {0}. Send this file to the staff when you ask for help.", "Diagnóstico guardado en tu Escritorio: {0}. Envía este archivo al equipo cuando pidas ayuda."),
		["diag.error"] = ("Could not save the diagnostics: {0}", "No se pudo guardar el diagnóstico: {0}"),
		["launcher.update.error"] = ("The launcher update could not be installed: {0} Try again, or download it from the website.", "No se pudo instalar la actualización del lanzador: {0} Inténtalo de nuevo o descárgala desde la web."),
		["game.install.exit"] = ("The game download stopped (code {0}){1}", "La descarga del juego se detuvo (código {0}){1}"),
		["game.join.stuck"] = ("RO3Emu stopped responding while starting the game{0}. Close other copies of the game, then try again.", "RO3Emu dejó de responder al iniciar el juego{0}. Cierra otras copias del juego e inténtalo de nuevo."),
		["state.pickdir"] = ("ro3.exe not found. Choose the game folder in Settings.", "No se encontró ro3.exe. Elige la carpeta del juego en Configuración."),
		["state.update"] = ("Version {0} is available.", "La versión {0} está disponible."),
		["state.repair"] = ("{0} game files differ from the release.", "{0} archivos del juego difieren de la versión oficial."),
		["state.tunnels.check"] = ("Checking the tunnels to the {server} server...", "Verificando túneles con el servidor {server}..."),
		["state.tunnels.fail"] = ("Could not connect to the {server} server. Check your internet connection.", "No se pudo conectar con el servidor {server}. Revisa tu conexión a internet."),
		["state.repair.retry"] = ("The game files were changed by an earlier patch. Restoring the official files, then patching again...", "Los archivos del juego fueron modificados por un parche anterior. Restaurando los archivos oficiales y volviendo a parchear..."),
		["state.patching"] = ("Patching and starting the game...", "Parcheando e iniciando el juego..."),
		["state.running"] = ("The game is running.", "El juego está en ejecución."),
		["state.closed"] = ("The game has closed. Ready to play again!", "El juego se ha cerrado. ¡Listo para volver a jugar!"),
		["state.restoring"] = ("Restoring the client to the official servers...", "Restaurando cliente a servidores oficiales..."),
		["state.restored"] = ("Client restored to the official version.", "Cliente restaurado correctamente a la versión oficial."),
		["state.restore.error"] = ("Restore failed: {0}", "Error al restaurar: {0}"),

		// game launch
		["game.noclient"] = ("ro3.exe was not found in the selected folder.", "No se encontró ro3.exe en la carpeta seleccionada."),
		["game.noro3emu"] = ("RO3Emu.exe was not found. Make sure you extracted every file of the patch.", "No se encontró RO3Emu.exe. Asegúrate de extraer todos los archivos del parche."),
		["game.noro3emu.short"] = ("RO3Emu.exe was not found.", "No se encontró RO3Emu.exe."),
		["game.patching"] = ("Patching and starting the game with RO3Emu...", "Parcheando e iniciando el juego con RO3Emu..."),
		["game.exit"] = ("RO3Emu exited with error code {0}{1}", "RO3Emu terminó con código de error {0}{1}"),
		["game.error"] = ("Could not run RO3Emu: {0}", "Error al ejecutar RO3Emu: {0}"),
		["game.restoring"] = ("Restoring the official client files...", "Restaurando archivos oficiales del cliente..."),
		["game.restore.exit"] = ("Restore exited with code {0}", "Restore terminó con código {0}"),

		// tunnels
		["tunnel.nocloudflared"] = ("cloudflared.exe was not found.", "No se encontró cloudflared.exe."),
		["tunnel.ports"] = ("Checking connection ports...", "Verificando puertos de conexión..."),
		["tunnel.opening"] = ("Opening the tunnels to the {server} server...", "Abriendo túneles con el servidor {server}..."),
		["tunnel.error"] = ("Could not start the tunnel for {0}: {1}", "Error iniciando túnel para {0}: {1}"),
		["tunnel.connected"] = ("Connected to the {server} server.", "Conexión con el servidor {server} establecida."),
		["tunnel.timeout"] = ("Timed out while connecting to the server.", "Tiempo de espera agotado al conectar con el servidor."),

		// window
		["webview2.missing"] = ("The launcher needs the Microsoft Edge WebView2 Runtime, which is not installed on this computer.\n\nOpen the download page?", "El launcher necesita Microsoft Edge WebView2 Runtime, que no está instalado en este equipo.\n\n¿Deseas abrir la página de descarga?"),
		["webview2.error"] = ("Could not start the launcher interface: {0}", "Error al inicializar la interfaz del launcher: {0}"),

		// browser sign-in (OAuth)
		["oauth.listen"] = ("Could not start the local sign-in listener (port {0} is busy): {1}", "No se pudo iniciar el escucha local de autenticación (puerto {0} ocupado): {1}"),
		["oauth.timeout"] = ("Signing in with {0} timed out or was cancelled.", "El tiempo de espera para iniciar sesión con {0} ha expirado o fue cancelado."),
		["oauth.denied"] = ("Sign-in cancelled or denied by {0}: {1}", "Inicio de sesión cancelado o denegado por {0}: {1}"),
		["oauth.state"] = ("Security validation failed (invalid state or missing code).", "Fallo de validación de seguridad (state inválido o código ausente)."),
		["oauth.exchange"] = ("Could not exchange the token with {0}: {1}", "Error al canjear token con {0}: {1}"),
		["oauth.noid"] = ("Could not get the user identifier from {0}.", "No se pudo obtener el identificador de usuario desde {0}."),
		["oauth.page.ok"] = ("Authentication successful!", "¡Autenticación Exitosa!"),
		["oauth.page.cancel"] = ("Authentication cancelled", "Autenticación Cancelada"),
		["oauth.page.okdesc"] = ("Your {0} account has been verified. You can close this tab and go back to the launcher.", "Tu cuenta de {0} ha sido verificada. Puedes cerrar esta pestaña y volver al launcher."),
		["oauth.page.faildesc"] = ("Could not complete the sign-in with {0}. Try again from the launcher.", "No se pudo completar el acceso con {0}. Inténtalo nuevamente desde el launcher."),

		// e-mail
		["email.hello"] = ("Hello", "Hola"),
		["email.footer"] = ("{server} · Automatically generated message.", "{server} · Mensaje generado automáticamente."),
		["email.verify.subject"] = ("[{server}] Account activation code", "[{server}] Código de Activación de Cuenta"),
		["email.verify.text"] = ("Hello {0},\n\nYour verification code to activate your {server} account is:\n\n{1}\n\nThis code is valid for 15 minutes.\n", "Hola {0},\n\nTu código de verificación para activar tu cuenta de {server} es:\n\n{1}\n\nEste código es válido por 15 minutos.\n"),
		["email.verify.title"] = ("Welcome to {server}!", "¡Bienvenido a {server}!"),
		["email.verify.intro"] = ("To activate your account and enter the game, type the following 6-digit code in the launcher:", "Para activar tu cuenta y poder ingresar al juego, ingresa el siguiente código de 6 dígitos en el launcher:"),
		["email.verify.expiry"] = ("This code expires in 15 minutes.", "Este código expira en 15 minutos."),
		["email.reset.subject"] = ("[{server}] Password reset code", "[{server}] Código de Restablecimiento de Contraseña"),
		["email.reset.text"] = ("Hello {0},\n\nWe received a request to reset your password. Your recovery code is:\n\n{1}\n\nThis code expires in 15 minutes.\nIf you did not request this change, you can ignore this message.\n", "Hola {0},\n\nHemos recibido una solicitud para restablecer tu contraseña. Tu código de recuperación es:\n\n{1}\n\nEste código expira en 15 minutos.\nSi no solicitaste este cambio, puedes ignorar este mensaje.\n"),
		["email.reset.title"] = ("Password reset", "Restablecimiento de Contraseña"),
		["email.reset.intro1"] = ("We received a request to change your {server} password.", "Hemos recibido una solicitud para cambiar tu contraseña en {server}."),
		["email.reset.intro2"] = ("Type the following 6-digit code in the launcher to set your new password:", "Ingresa el siguiente código de 6 dígitos en el launcher para definir tu nueva contraseña:"),
		["email.reset.expiry"] = ("This code expires in 15 minutes. If you did not make this request, your account is still safe.", "Este código expira en 15 minutos. Si no realizaste esta solicitud, tu cuenta sigue segura."),
		["email.dev"] = ("[DEV] Code generated: {0} (saved in data/sent_emails.log). Configure data/smtp_config.json to send real e-mails.", "[DEV] Código generado: {0} (guardado en data/sent_emails.log). Configura data/smtp_config.json para envío real."),
		["email.smtp.error"] = ("Could not send the e-mail through SMTP: {0} (the code is available in data/sent_emails.log)", "Error al enviar correo vía SMTP: {0} (Código disponible en data/sent_emails.log)"),

		// local account store
		["db.user.length"] = ("Account name: 4-24 letters, digits or _.", "Nombre de cuenta: 4-24 letras, números o _."),
		["db.user.chars"] = ("The username can only contain letters, numbers, hyphens and underscores.", "El nombre de usuario solo puede contener letras, números, guiones y guiones bajos."),
		["db.pass.mismatch"] = ("The passwords do not match.", "Las contraseñas no coinciden."),
		["db.registered"] = ("Account '{0}' registered!", "¡Cuenta '{0}' registrada correctamente!"),
		["db.user.taken"] = ("The username is already in use. Please choose another one.", "El nombre de usuario ya está en uso. Por favor, elige otro."),
		["db.register.error"] = ("Could not register the account: {0}", "Error al registrar cuenta: {0}"),
		["db.email.verified"] = ("The e-mail is already verified.", "El correo ya está verificado."),
		["db.email.none"] = ("The account has no valid e-mail.", "La cuenta no tiene un correo válido."),
		["db.pass.reset"] = ("Password reset.", "Contraseña restablecida correctamente."),
		["db.locked"] = ("The account is temporarily locked after too many attempts.", "La cuenta está temporalmente bloqueada por demasiados intentos."),
		["db.verify.first"] = ("You must verify your e-mail before signing in.", "Debes verificar tu correo antes de iniciar sesión."),
		["db.locked.now"] = ("Account temporarily locked after too many attempts.", "Cuenta bloqueada temporalmente por demasiados intentos."),
		["db.pass.wrong"] = ("Wrong password.", "Contraseña incorrecta."),
		["db.signed.in"] = ("Signed in.", "Inicio de sesión exitoso."),
		["db.welcome.back"] = ("Welcome back, {0}!", "¡Bienvenido de nuevo, {0}!"),
		["db.oauth.created"] = ("Account created with {0} as '{1}'!", "¡Cuenta creada exitosamente con {0} como '{1}'!"),
		["db.code.invalid"] = ("Invalid, used or expired code.", "Código inválido, usado o expirado."),
		["db.code.activated"] = ("E-mail verified. You can sign in now.", "Correo verificado. Ya puedes iniciar sesión."),
		["db.code.recovery"] = ("Recovery code accepted.", "Código de recuperación validado."),
		["db.email.required"] = ("The e-mail is required.", "El correo electrónico es obligatorio."),
		["db.email.invalid"] = ("The e-mail is not valid.", "El correo electrónico no es válido."),
		["db.pass.min"] = ("Password: at least 8 characters, with letters and numbers.", "Contraseña: al menos 8 caracteres, con letras y números."),
		["db.pass.numbers"] = ("The password must contain at least 2 numbers.", "La contraseña debe contener al menos 2 números."),
		["db.pass.symbol"] = ("The password must contain at least 1 special symbol.", "La contraseña debe contener al menos 1 símbolo especial."),
	};
}
