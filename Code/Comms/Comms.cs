namespace MilitaryRP;

/// <summary>
/// Actions from the radial menu (Q): drill commands, reports to the unit with a marker,
/// gestures, showing the military ID, calling the administration. The client asks, the host checks
/// and sends the result to whoever should see it. The screen state (banners, markers) lives here
/// and is drawn by <see cref="MilitaryHud"/>.
/// </summary>
public static class Comms
{
	static CommsConfig Config => CommsConfig.Current;

	// ---------- client state ----------

	public sealed record Marker( Vector3 Position, string Label, string Icon, string Color, RealTimeSince Age );

	static readonly List<Marker> _markers = new();

	/// <summary>
	/// Report markers still on screen.
	/// </summary>
	public static IReadOnlyList<Marker> Markers
	{
		get
		{
			_markers.RemoveAll( x => x.Age > Config.MarkerSeconds );
			return _markers;
		}
	}

	/// <summary>
	/// Drill command in big letters for a few seconds: ("СМИРНО!", "Сержант Иванов").
	/// </summary>
	public static (string Text, string From, RealTimeSince Age)? Command { get; private set; }

	/// <summary>
	/// Announcement from HQ (/ess), shown longer.
	/// </summary>
	public static (string Text, RealTimeSince Age)? Announcement { get; private set; }

	public static bool CommandVisible => Command is { } c && c.Age < 4f;
	public static bool AnnouncementVisible => Announcement is { } a && a.Age < 10f;

	// ---------- permissions (shared, the host checks again) ----------

	/// <summary>
	/// Staff, or rank at least <see cref="CommsConfig.CommandMinRank"/> (officers if that rank isn't on the soldier's ladder).
	/// </summary>
	public static bool CanGiveCommands( Soldier soldier )
	{
		if ( !soldier.IsValid() ) return false;
		if ( soldier.IsStaffEventMaster ) return true;
		if ( string.IsNullOrEmpty( Config.CommandMinRank ) ) return true;

		var required = UnitCatalog.GetRankIndex( soldier.Unit, Config.CommandMinRank );
		return required >= 0 ? soldier.RankIndex >= required : soldier.IsOfficer;
	}

	// ---------- requests (client → host) ----------

	static readonly Dictionary<Guid, RealTimeSince> _lastRequest = new();

	/// <summary>
	/// Host: the caller's soldier, at most one request a second.
	/// </summary>
	static Soldier Caller()
	{
		var caller = Rpc.Caller;
		if ( caller is null ) return null;

		if ( _lastRequest.TryGetValue( caller.Id, out var since ) && since < 1f ) return null;
		_lastRequest[caller.Id] = 0;

		return Soldier.FindByConnection( caller );
	}

	[Rpc.Host]
	public static void RequestCommand( int index )
	{
		var sender = Caller();
		if ( sender is null || index < 0 || index >= Config.DrillCommands.Count ) return;

		if ( !CanGiveCommands( sender ) )
		{
			Notify.Send( sender.OwnerConnection, "Строевые команды — от младшего сержанта" );
			return;
		}

		var text = Config.DrillCommands[index];
		var from = $"{sender.Rank?.Name} {sender.Nick}".Trim();
		var position = sender.WorldPosition;
		var hearers = Soldier.All
			.Where( x => x.WorldPosition.Distance( position ) <= Config.CommandRadius )
			.Select( x => x.OwnerConnection )
			.Where( x => x is not null )
			.Distinct()
			.ToList();

		using ( Rpc.FilterInclude( hearers ) )
		{
			ReceiveCommand( text, from );
		}

		ChatSystem.Deliver( hearers, $"[Команда] {from}: {text}", sender.OwnerConnection?.SteamId.Value ?? 0 );

		// Only a command someone else heard counts towards tasks.
		if ( hearers.Count > 1 ) DailyTasks.Count( sender, DailyTasks.Command );
	}

	[Rpc.Host]
	public static void RequestReport( int index, Vector3 aimPoint )
	{
		var sender = Caller();
		if ( sender is null || index < 0 || index >= Config.Reports.Count ) return;

		var report = Config.Reports[index];

		// Aim points far from the sender are not believed.
		var position = report.AtAim && aimPoint.Distance( sender.WorldPosition ) < 6000f
			? aimPoint
			: sender.WorldPosition + Vector3.Up * 40f;

		var members = Soldier.All
			.Where( x => x.UnitId == sender.UnitId )
			.Select( x => x.OwnerConnection )
			.Where( x => x is not null )
			.Distinct()
			.ToList();

		var label = $"{report.Text} — {sender.Nick}";
		using ( Rpc.FilterInclude( members ) )
		{
			ReceiveMarker( position, label, report.Icon ?? "flag", report.Color ?? "#b7c26a" );
		}

		var unit = sender.Unit;
		ChatSystem.Deliver( members, $"[Рация {unit?.ShortName ?? unit?.Name}] {sender.Rank?.Name} {sender.Nick}: {report.Text}", 0 );
		DailyTasks.Count( sender, DailyTasks.Report );
	}

	[Rpc.Host]
	public static void RequestGesture( int index )
	{
		var sender = Caller();
		if ( sender is null || index < 0 || index >= Config.Gestures.Count ) return;

		ChatSystem.Local( sender, Config.LocalRadius, $"* {ChatSystem.Name( sender )} {Config.Gestures[index]}" );
		DailyTasks.Count( sender, DailyTasks.Gesture );
	}

	[Rpc.Host]
	public static void RequestRoll()
	{
		var sender = Caller();
		if ( sender is not null ) ChatSystem.Roll( sender, 6 );
	}

	/// <summary>
	/// Show my military ID to the soldier I'm looking at: his scoreboard opens on my card.
	/// </summary>
	[Rpc.Host]
	public static void RequestShowCard( int targetNumber )
	{
		var sender = Caller();
		var target = Soldier.FindByNumber( targetNumber );
		if ( sender is null || target?.OwnerConnection is null || target == sender ) return;

		if ( target.WorldPosition.Distance( sender.WorldPosition ) > 250f )
		{
			Notify.Send( sender.OwnerConnection, "Подойдите ближе" );
			return;
		}

		using ( Rpc.FilterInclude( target.OwnerConnection ) )
		{
			ReceiveShowCard( sender.CharacterNumber );
		}

		Notify.Send( sender.OwnerConnection, $"Вы показали военный билет: {target.Nick}" );
		ChatSystem.Local( sender, Config.LocalRadius, $"* {ChatSystem.Name( sender )} показывает военный билет {target.Nick}" );
	}

	[Rpc.Host]
	public static void RequestCallAdmin()
	{
		var sender = Caller();
		if ( sender is not null ) ChatSystem.ToAdmins( sender, "вызывает администрацию" );
	}

	// ---------- host → clients ----------

	/// <summary>
	/// Host: HQ announcement banner on every screen.
	/// </summary>
	public static void Banner( string text ) => ReceiveAnnouncement( text );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveCommand( string text, string from )
	{
		Command = (text.ToUpperInvariant(), from, 0);
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveMarker( Vector3 position, string label, string icon, string color )
	{
		_markers.Add( new Marker( position, label, icon, color, 0 ) );
		if ( _markers.Count > 12 ) _markers.RemoveAt( 0 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveAnnouncement( string text )
	{
		Announcement = (text, 0);
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ReceiveShowCard( int number )
	{
		GameMenus.ShowCard( number );
		var from = Soldier.FindByNumber( number );
		if ( from.IsValid() ) Notify.Local( $"{from.Nick} показывает вам военный билет" );
	}

	// ---------- client helpers ----------

	/// <summary>
	/// Where the local player is looking: the first thing hit within 6000 units.
	/// </summary>
	public static Vector3 AimPoint()
	{
		var camera = Game.ActiveScene?.Camera;
		var me = Soldier.Local;
		if ( !camera.IsValid() ) return me?.WorldPosition ?? Vector3.Zero;

		var start = camera.WorldPosition;
		var tr = Game.ActiveScene.Trace.Ray( start, start + camera.WorldRotation.Forward * 6000f )
			.IgnoreGameObjectHierarchy( me?.GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Run();

		return tr.EndPosition;
	}

	/// <summary>
	/// The soldier the local player is looking at, within <paramref name="range"/>.
	/// </summary>
	public static Soldier LookedAt( float range )
	{
		var camera = Game.ActiveScene?.Camera;
		var me = Soldier.Local;
		if ( !camera.IsValid() ) return null;

		var start = camera.WorldPosition;
		var tr = Game.ActiveScene.Trace.Ray( start, start + camera.WorldRotation.Forward * range )
			.IgnoreGameObjectHierarchy( me?.GameObject )
			.WithoutTags( "trigger", "playerclip" )
			.Radius( 6 )
			.UseHitboxes()
			.Run();

		return tr.Hit ? tr.GameObject?.Root?.GetComponent<Soldier>() : null;
	}
}
