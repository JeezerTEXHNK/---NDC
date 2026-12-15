namespace MilitaryRP;

/// <summary>
/// Staff actions. Each action is a console command (typed by the player, runs on his machine)
/// that forwards to a host RPC. The host checks permissions before doing anything,
/// so typing a command without rights does nothing.
///
/// These are the phase 0 tools; the scoreboard / player card UI will call the same RPCs later.
/// </summary>
public static class AdminCommands
{
	// ---------- console commands (client side) ----------

	[ConCmd( "mrp_units" )]
	public static void ListUnits()
	{
		foreach ( var unit in UnitCatalog.Units )
		{
			var ranks = string.Join( ", ", UnitCatalog.GetLadder( unit )?.Ranks.Select( x => x.Id ) ?? Enumerable.Empty<string>() );
			var services = unit.HasServices ? $"  службы: {string.Join( ", ", unit.Services.Select( x => x.Id ) )}" : "";
			Log.Info( $"{unit.Id} — {unit.Name}{services}" );
			Log.Info( $"    звания: {ranks}" );
		}
	}

	[ConCmd( "mrp_players" )]
	public static void ListPlayers()
	{
		foreach ( var soldier in Soldier.All.OrderBy( x => x.CharacterNumber ) )
		{
			Log.Info( soldier.ToString() );
		}
	}

	/// <summary>
	/// mrp_setunit 53 recon41 private
	/// mrp_setunit 53 vehicle_regiment lieutenant aviation
	/// </summary>
	[ConCmd( "mrp_setunit" )]
	public static void SetUnitCmd( int number, string unitId, string rankId = "", string serviceId = "" )
	{
		RequestAssign( number, unitId, rankId, serviceId );
	}

	/// <summary>
	/// mrp_setrank 53 sergeant — change rank inside the current unit.
	/// </summary>
	[ConCmd( "mrp_setrank" )]
	public static void SetRankCmd( int number, string rankId )
	{
		var target = Soldier.FindByNumber( number );
		if ( target is null )
		{
			Log.Warning( $"Игрок {number} не найден" );
			return;
		}

		RequestAssign( number, target.UnitId, rankId, target.ServiceId ?? "" );
	}

	[ConCmd( "mrp_kick" )]
	public static void KickCmd( int number, string reason = "" ) => RequestKick( number, reason );

	[ConCmd( "mrp_respawn" )]
	public static void RespawnCmd( int number ) => RequestRespawn( number );

	[ConCmd( "mrp_bring" )]
	public static void BringCmd( int number ) => RequestBring( number );

	[ConCmd( "mrp_goto" )]
	public static void GotoCmd( int number ) => RequestGoto( number );

	// ---------- host RPCs ----------

	[Rpc.Host]
	public static void RequestAssign( int number, string unitId, string rankId, string serviceId )
	{
		var caller = Rpc.Caller;
		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null )
		{
			Reply( caller, $"Игрок {number:0000} не найден" );
			return;
		}

		var unit = UnitCatalog.GetUnit( unitId );
		var rank = string.IsNullOrEmpty( rankId ) ? UnitCatalog.GetStartRank( unit ) : UnitCatalog.GetRank( unit, rankId );
		var service = unit is { HasServices: true }
			? (string.IsNullOrEmpty( serviceId ) ? unit.Services[0] : unit.GetService( serviceId ))
			: null;

		var error = AdminSystem.CheckAssign( caller, target, unit, rank, service );
		if ( error is not null )
		{
			Reply( caller, $"Отказано: {error}" );
			return;
		}

		var record = target.Record;
		var before = target.ToString();

		record.UnitId = unit.Id;
		record.RankId = rank.Id;
		record.ServiceId = service?.Id;
		record.GetUnitProgress( unit.Id );

		target.ApplyRecord( record );
		GameManager.Instance?.SaveSoldier( target );

		var log = $"{caller?.DisplayName} изменил: {before} → {target}";
		Log.Info( $"[MilitaryRP] {log}" );

		// The host already sees the line above in its own console.
		if ( caller != Connection.Local ) Reply( caller, log );
	}

	[Rpc.Host]
	public static void RequestKick( int number, string reason )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		var connection = target?.OwnerConnection;
		if ( connection is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( connection.IsHost ) { Reply( caller, "Нельзя кикнуть хоста" ); return; }

		Log.Info( $"[MilitaryRP] {caller?.DisplayName} кикнул {target}: {reason}" );
		connection.Kick( string.IsNullOrWhiteSpace( reason ) ? "Кик администратором" : reason );
	}

	[Rpc.Host]
	public static void RequestRespawn( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		GameManager.Instance?.Respawn( target );
	}

	[Rpc.Host]
	public static void RequestBring( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var admin = Soldier.FindByConnection( caller );
		var target = Soldier.FindByNumber( number );
		if ( admin is null || target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		target.TeleportTo( admin.WorldPosition + admin.WorldRotation.Forward * 64f, admin.WorldRotation );
	}

	[Rpc.Host]
	public static void RequestGoto( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var admin = Soldier.FindByConnection( caller );
		var target = Soldier.FindByNumber( number );
		if ( admin is null || target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		admin.TeleportTo( target.WorldPosition + target.WorldRotation.Forward * 64f, target.WorldRotation );
	}

	// ---------- replies ----------

	/// <summary>
	/// Host → one client: print a message in that client's console.
	/// </summary>
	static void Reply( Connection to, string message )
	{
		if ( to is null ) return;

		using ( Rpc.FilterInclude( to ) )
		{
			ShowReply( message );
		}
	}

	[Rpc.Broadcast]
	static void ShowReply( string message )
	{
		Log.Info( $"[MilitaryRP] {message}" );
	}
}
