namespace MilitaryRP;

/// <summary>
/// RP chat on top of the engine's built-in chat (Enter). The host catches every message
/// (<see cref="GameManager"/> implements IChatEvent), suppresses the original and delivers its own
/// formatted line only to the people who should hear it:
///
///   text          — nearby (LocalRadius)
///   /w, /y        — whisper / yell (smaller / larger radius)
///   /me, /do, /try, /roll — RP actions nearby
///   /r            — radio, on the channel the sender has selected
///   /ooc or //    — out of character, everyone
///   /pm N text    — private message
///   /a            — to the administration
///   /ess          — announcement from HQ to everyone (staff)
///   /help         — this list
/// </summary>
public static class ChatSystem
{
	static CommsConfig Config => CommsConfig.Current;

	/// <summary>
	/// Muted players (mrp_gag), by SteamID, until when.
	/// </summary>
	static readonly Dictionary<long, RealTimeUntil> _gagged = new();

	public static readonly string[] Help =
	{
		"Чат: текст — рядом; /w — шёпот; /y — крик",
		"/me действие · /do описание · /try попытка · /roll [N] — кубик",
		"/r — рация, на выбранном канале · /ooc или // — общий OOC-чат",
		"/pm номер текст — личное сообщение · /a — администрации",
		"Администрация: /ess текст — объявление штаба всем",
	};

	// ---------- host: incoming ----------

	public static void OnChatMessage( ChatMessageEvent e )
	{
		if ( !Networking.IsHost || e.Sender is null ) return;

		// Everything is delivered by us, formatted and filtered.
		e.Suppress = true;

		var text = e.Message?.Trim();
		if ( string.IsNullOrEmpty( text ) ) return;

		var sender = Soldier.FindByConnection( e.Sender );
		if ( sender is null )
		{
			// Still loading: plain out-of-character line.
			Deliver( Connection.All, $"[OOC] {e.Sender.DisplayName}: {text}", e.Sender.SteamId.Value );
			return;
		}

		var steamId = e.Sender.SteamId.Value;
		var isAdminCall = text.StartsWith( "/a ", StringComparison.OrdinalIgnoreCase );
		if ( !isAdminCall && _gagged.TryGetValue( steamId, out var until ) && until > 0 )
		{
			Notify.Send( e.Sender, $"Вам запрещено писать в чат ещё {Math.Ceiling( until.Relative )} с (можно только /a)" );
			return;
		}

		if ( text.StartsWith( "//" ) )
		{
			Ooc( sender, text[2..].Trim() );
			return;
		}

		if ( !text.StartsWith( "/" ) )
		{
			Local( sender, Config.LocalRadius, $"{Name( sender )}: {text}" );
			return;
		}

		var space = text.IndexOf( ' ' );
		var command = (space < 0 ? text : text[..space]).ToLowerInvariant();
		var rest = space < 0 ? "" : text[(space + 1)..].Trim();

		switch ( command )
		{
			case "/w":
				if ( rest.Length > 0 ) Local( sender, Config.WhisperRadius, $"{Name( sender )} (шёпотом): {rest}" );
				break;

			case "/y":
				if ( rest.Length > 0 ) Local( sender, Config.YellRadius, $"{Name( sender )} (кричит): {rest.ToUpperInvariant()}" );
				break;

			case "/me":
				if ( rest.Length > 0 )
				{
					Local( sender, Config.LocalRadius, $"* {Name( sender )} {rest}" );
					CountRoleplay( sender, rest );
				}
				break;

			case "/do":
				if ( rest.Length > 0 )
				{
					Local( sender, Config.LocalRadius, $"* {rest} ({Name( sender )})" );
					CountRoleplay( sender, rest );
				}
				break;

			case "/try":
				if ( rest.Length > 0 )
				{
					var success = Random.Shared.Next( 2 ) == 0;
					Local( sender, Config.LocalRadius, $"* {Name( sender )} {rest} — {(success ? "удачно" : "неудачно")}" );
					CountRoleplay( sender, rest );
				}
				break;

			case "/roll":
				Roll( sender, int.TryParse( rest, out var sides ) ? sides : 6 );
				break;

			case "/r":
				if ( rest.Length > 0 ) Radio( sender, rest );
				break;

			case "/ooc":
				if ( rest.Length > 0 ) Ooc( sender, rest );
				break;

			case "/pm":
				PrivateMessage( sender, rest );
				break;

			case "/a":
				if ( rest.Length > 0 ) ToAdmins( sender, rest );
				break;

			case "/ess":
				Announce( e.Sender, rest );
				break;

			case "/help":
				foreach ( var line in Help )
					Deliver( new[] { e.Sender }, line, 0 );
				break;

			default:
				Notify.Send( e.Sender, $"Неизвестная команда {command}. Список: /help" );
				break;
		}
	}

	// ---------- channels ----------

	/// <summary>
	/// "0001 Ник"
	/// </summary>
	public static string Name( Soldier soldier ) => $"{soldier.NumberText} {soldier.Nick}";

	/// <summary>
	/// Everyone within <paramref name="radius"/> of the sender (himself included).
	/// </summary>
	public static void Local( Soldier sender, float radius, string line )
	{
		var position = sender.WorldPosition;
		var hearers = Soldier.All.Where( x => x.WorldPosition.Distance( position ) <= radius );
		Deliver( Connections( hearers ), line, SteamOf( sender ) );
	}

	static readonly Dictionary<long, RealTimeSince> _lastRoleplay = new();

	/// <summary>
	/// /me, /do and /try count towards tasks: a real sentence, at most one every 10 seconds.
	/// </summary>
	static void CountRoleplay( Soldier sender, string text )
	{
		if ( text.Trim().Length < 6 ) return;

		var key = sender.SteamIdValue;
		if ( _lastRoleplay.TryGetValue( key, out var since ) && since < 10f ) return;
		_lastRoleplay[key] = 0;

		DailyTasks.Count( sender, DailyTasks.Roleplay );
	}

	public static void Roll( Soldier sender, int sides )
	{
		sides = Math.Clamp( sides, 2, 1000 );
		var value = Random.Shared.Next( 1, sides + 1 );
		Local( sender, Config.LocalRadius, $"🎲 {Name( sender )} бросает кубик (1–{sides}): {value}" );
	}

	static void Radio( Soldier sender, string text )
	{
		var radio = sender.GetComponent<SoldierRadio>();
		if ( !radio.IsValid() ) return;

		if ( radio.Refusal( voice: false ) is { } reason )
		{
			Notify.Send( sender.OwnerConnection, reason );
			return;
		}

		var hearers = SoldierRadio.All.Where( x => x == radio || x.Hears( radio ) ).Select( x => x.Soldier );
		var rank = sender.Rank?.Name ?? "";
		Deliver( Connections( hearers ), $"[Рация {radio.Current.TitleFor( sender )}] {rank} {sender.Nick}: {text}", SteamOf( sender ) );
	}

	static void Ooc( Soldier sender, string text )
	{
		if ( text.Length == 0 ) return;
		Deliver( Connection.All, $"[OOC] {Name( sender )}: {text}", SteamOf( sender ) );
	}

	static void PrivateMessage( Soldier sender, string rest )
	{
		var caller = sender.OwnerConnection;
		var space = rest.IndexOf( ' ' );
		if ( space < 0 || !int.TryParse( rest[..space], out var number ) )
		{
			Notify.Send( caller, "Формат: /pm номер текст" );
			return;
		}

		var target = Soldier.FindByNumber( number );
		var text = rest[(space + 1)..].Trim();
		if ( target?.OwnerConnection is null ) { Notify.Send( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( text.Length == 0 ) return;

		Deliver( new[] { target.OwnerConnection }, $"[ЛС от {Name( sender )}] {text}", SteamOf( sender ) );
		Deliver( new[] { caller }, $"[ЛС для {Name( target )}] {text}", SteamOf( sender ) );
	}

	/// <summary>
	/// Players: a request to the administration (they see it, plus the sender). Staff: staff chat.
	/// </summary>
	public static void ToAdmins( Soldier sender, string text )
	{
		var staff = Soldier.All.Where( x => AdminSystem.Level( x.OwnerConnection ) > 0 );
		var fromStaff = AdminSystem.Level( sender.OwnerConnection ) > 0;
		var line = fromStaff ? $"[Админ-чат] {Name( sender )}: {text}" : $"[Администрации] {Name( sender )}: {text}";

		var recipients = Connections( staff ).Append( sender.OwnerConnection ).Where( x => x is not null ).Distinct();
		Deliver( recipients, line, SteamOf( sender ) );

		if ( !fromStaff && !staff.Any() )
			Notify.Send( sender.OwnerConnection, "Сейчас нет администрации в сети" );
	}

	/// <summary>
	/// "Единая система связи": a line in everyone's chat and a banner on everyone's screen. Staff only.
	/// </summary>
	public static void Announce( Connection caller, string text )
	{
		if ( !AdminSystem.IsEventMaster( caller ) ) { Notify.Send( caller, "Объявления штаба — только администрация и ивентеры" ); return; }
		if ( string.IsNullOrWhiteSpace( text ) ) { Notify.Send( caller, "Формат: /ess текст" ); return; }

		text = text.Trim();
		Deliver( Connection.All, $"📢 ШТАБ: {text}", 0 );
		Comms.Banner( text );
		Log.Info( $"[MilitaryRP] {caller?.DisplayName} — объявление штаба: {text}" );
	}

	// ---------- gag ----------

	public static void Gag( long steamId, float seconds )
	{
		if ( seconds <= 0 ) _gagged.Remove( steamId );
		else _gagged[steamId] = seconds;
	}

	// ---------- delivery ----------

	static long SteamOf( Soldier soldier ) => soldier?.OwnerConnection?.SteamId.Value ?? 0;

	static IEnumerable<Connection> Connections( IEnumerable<Soldier> soldiers )
		=> soldiers.Select( x => x.OwnerConnection ).Where( x => x is not null ).Distinct();

	/// <summary>
	/// Host → these connections: a line in the chat.
	/// </summary>
	public static void Deliver( IEnumerable<Connection> to, string line, long fromSteamId )
	{
		var list = to.Where( x => x is not null ).Distinct().ToList();
		if ( list.Count == 0 || string.IsNullOrEmpty( line ) ) return;

		// Lines the host doesn't receive itself still end up in the server log.
		if ( !list.Contains( Connection.Local ) ) Log.Info( $"[Чат] {line}" );

		using ( Rpc.FilterInclude( list ) )
		{
			Receive( line, fromSteamId );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Receive( string line, long fromSteamId )
	{
		// Each player's own Steam chat filter applies to what other players wrote.
		if ( fromSteamId != 0 )
			line = Sandbox.Utility.Steam.FilterChat( line, fromSteamId );

		if ( Sandbox.Platform.Chat.Enabled )
			Sandbox.Platform.Chat.AddText( line );
		else
			Notify.Local( line );
	}
}
