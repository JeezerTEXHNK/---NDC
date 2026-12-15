namespace MilitaryRP;

/// <summary>
/// Staff actions. Each action is a console command (typed by the player, runs on his machine)
/// that forwards to a host RPC. The host checks permissions before doing anything,
/// so typing a command without rights does nothing.
///
/// The scoreboard's player card (TAB) calls the same RPCs.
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

	[ConCmd( "mrp_weapons" )]
	public static void ListWeapons()
	{
		foreach ( var weapon in WeaponCatalog.Weapons )
		{
			var units = weapon.Units.Count == 0 ? "все" : string.Join( ", ", weapon.Units );
			var rank = string.IsNullOrEmpty( weapon.MinRank ) ? "" : $", от звания {weapon.MinRank}";
			var spawn = weapon.SpawnWith ? ", выдаётся при спавне" : "";
			Log.Info( $"{weapon.Id} — {weapon.Name} (слот {weapon.Slot}, урон {weapon.Damage}){spawn}" );
			Log.Info( $"    подразделения: {units}{rank}" );
		}
	}

	/// <summary>
	/// mrp_give 53 m4a1 — give a weapon regardless of unit/rank rules.
	/// </summary>
	[ConCmd( "mrp_give" )]
	public static void GiveCmd( int number, string weaponId ) => RequestGive( number, weaponId );

	/// <summary>
	/// mrp_hp 53 — full health (revives a dead player where he lies); mrp_hp 53 40 — set health.
	/// </summary>
	[ConCmd( "mrp_hp" )]
	public static void HealthCmd( int number, float amount = -1 ) => RequestHealth( number, amount );

	[ConCmd( "mrp_slay" )]
	public static void SlayCmd( int number ) => RequestSlay( number );

	/// <summary>
	/// Takes every weapon and all ammo away.
	/// </summary>
	[ConCmd( "mrp_strip" )]
	public static void StripCmd( int number ) => RequestStrip( number );

	/// <summary>
	/// mrp_return 53 — back to where he was before the last bring / goto.
	/// </summary>
	[ConCmd( "mrp_return" )]
	public static void ReturnCmd( int number ) => RequestReturn( number );

	/// <summary>
	/// mrp_promote 53 — one rank up inside the current unit.
	/// </summary>
	[ConCmd( "mrp_promote" )]
	public static void PromoteCmd( int number ) => RequestRankStep( number, 1 );

	[ConCmd( "mrp_demote" )]
	public static void DemoteCmd( int number ) => RequestRankStep( number, -1 );

	/// <summary>
	/// mrp_ban 53 60 "причина" — ban for 60 minutes; 0 minutes = permanent.
	/// </summary>
	[ConCmd( "mrp_ban" )]
	public static void BanCmd( int number, int minutes, string reason = "" ) => RequestBan( number, minutes, reason );

	/// <summary>
	/// mrp_unban 7656119xxxxxxxxxx — by SteamID64 (banned players are offline, so no number).
	/// </summary>
	[ConCmd( "mrp_unban" )]
	public static void UnbanCmd( string steamId )
	{
		if ( !long.TryParse( steamId, out var id ) )
		{
			Log.Warning( "Укажите SteamID64 (список: mrp_bans)" );
			return;
		}

		RequestUnban( id );
	}

	[ConCmd( "mrp_bans" )]
	public static void BansCmd() => RequestBanList();

	// ---------- host RPCs ----------

	[Rpc.Host]
	public static void RequestAssign( int number, string unitId, string rankId, string serviceId )
	{
		Assign( Rpc.Caller, number, unitId, rankId, serviceId );
	}

	/// <summary>
	/// One rank up (+1) or down (-1) on the soldier's ladder, same unit and service.
	/// The usual rules apply: officers only below their own rank, inside their own unit.
	/// </summary>
	[Rpc.Host]
	public static void RequestRankStep( int number, int delta )
	{
		var caller = Rpc.Caller;
		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		var ladder = UnitCatalog.GetLadder( target.Unit );
		var index = target.RankIndex + Math.Sign( delta );
		if ( ladder is null || index < 0 || index >= ladder.Ranks.Count )
		{
			Reply( caller, delta > 0 ? "Это высшее звание подразделения" : "Это низшее звание подразделения" );
			return;
		}

		Assign( caller, number, target.UnitId, ladder.Ranks[index].Id, target.ServiceId ?? "" );
	}

	static void Assign( Connection caller, int number, string unitId, string rankId, string serviceId )
	{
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

		// New unit or rank: take away weapons that are no longer allowed and hand out the new basic kit.
		Loadout.StripForbidden( target );
		if ( target.GetComponent<SoldierHealth>() is not { IsDead: true } )
			Loadout.GiveSpawnLoadout( target );

		Audit( caller, $"{caller?.DisplayName} изменил: {before} → {target}" );

		var targetConnection = target.OwnerConnection;
		if ( targetConnection is not null && targetConnection != caller )
			Notify.Send( targetConnection, $"Вы назначены: {target.DisplayTitle}" );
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
		if ( !AdminSystem.Outranks( caller, connection ) ) { Reply( caller, "Нельзя применить к старшей администрации" ); return; }

		Audit( caller, $"{caller?.DisplayName} кикнул {target}: {reason}" );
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
		Audit( caller, $"{caller?.DisplayName} отправил на респавн {target}" );
	}

	[Rpc.Host]
	public static void RequestBring( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var admin = Soldier.FindByConnection( caller );
		var target = Soldier.FindByNumber( number );
		if ( admin is null || target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		RememberPosition( target );
		target.TeleportTo( admin.WorldPosition + admin.WorldRotation.Forward * 64f, admin.WorldRotation );
		Audit( caller, $"{caller?.DisplayName} призвал {target}" );
	}

	[Rpc.Host]
	public static void RequestGoto( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var admin = Soldier.FindByConnection( caller );
		var target = Soldier.FindByNumber( number );
		if ( admin is null || target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		RememberPosition( admin );
		admin.TeleportTo( target.WorldPosition + target.WorldRotation.Forward * 64f, target.WorldRotation );
	}

	/// <summary>
	/// Where each soldier was before the last bring / goto, by character number. Host only.
	/// </summary>
	static readonly Dictionary<int, Transform> _returnPoints = new();

	static void RememberPosition( Soldier soldier )
	{
		_returnPoints[soldier.CharacterNumber] = new Transform( soldier.WorldPosition, soldier.WorldRotation );
	}

	[Rpc.Host]
	public static void RequestReturn( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		if ( !_returnPoints.Remove( number, out var point ) )
		{
			Reply( caller, "Некуда возвращать: игрока не призывали и он не телепортировался" );
			return;
		}

		target.TeleportTo( point.Position, point.Rotation );
		Audit( caller, $"{caller?.DisplayName} вернул {target}" );
	}

	[Rpc.Host]
	public static void RequestGive( int number, string weaponId )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		var weapon = WeaponCatalog.Get( weaponId );
		if ( weapon is null ) { Reply( caller, $"Нет оружия '{weaponId}' (список: mrp_weapons)" ); return; }

		if ( target.GetComponent<SoldierHealth>() is { IsDead: true } ) { Reply( caller, "Игрок мёртв" ); return; }

		if ( !Loadout.Give( target, weapon ) ) { Reply( caller, "Нет свободного слота" ); return; }

		Audit( caller, $"{caller?.DisplayName} выдал {weapon.Name} → {target}" );
	}

	[Rpc.Host]
	public static void RequestHealth( int number, float amount )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		var health = target?.GetComponent<SoldierHealth>();
		if ( health is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		if ( amount < 0 || health.IsDead )
		{
			var wasDead = health.IsDead;
			health.Revive();
			if ( wasDead ) Loadout.GiveSpawnLoadout( target );
		}
		else
		{
			health.SetHealth( amount );
		}

		Audit( caller, $"{caller?.DisplayName} установил здоровье {target}: {health.Health.CeilToInt()}" );
	}

	[Rpc.Host]
	public static void RequestSlay( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		var health = target?.GetComponent<SoldierHealth>();
		if ( health is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( !AdminSystem.Outranks( caller, target.OwnerConnection ) ) { Reply( caller, "Нельзя применить к старшей администрации" ); return; }
		if ( health.IsDead ) { Reply( caller, "Игрок уже мёртв" ); return; }

		health.Die( null, "Убит администрацией" );
		Audit( caller, $"{caller?.DisplayName} убил {target}" );
	}

	[Rpc.Host]
	public static void RequestStrip( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( !AdminSystem.Outranks( caller, target.OwnerConnection ) ) { Reply( caller, "Нельзя применить к старшей администрации" ); return; }

		Loadout.StripAll( target );
		Audit( caller, $"{caller?.DisplayName} изъял оружие у {target}" );
	}

	/// <param name="minutes">0 or less = permanent.</param>
	[Rpc.Host]
	public static void RequestBan( int number, int minutes, string reason )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		var connection = target?.OwnerConnection;
		if ( connection is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( connection.IsHost ) { Reply( caller, "Нельзя забанить хоста" ); return; }
		if ( !AdminSystem.Outranks( caller, connection ) ) { Reply( caller, "Нельзя применить к старшей администрации" ); return; }

		var ban = BanList.Add( target.SteamIdValue, target.Nick, minutes, reason, caller?.DisplayName ?? "консоль" );
		Audit( caller, $"{caller?.DisplayName} забанил {target}: {ban.Describe()}" );

		connection.Kick( BanList.Check( target.SteamIdValue ) );
	}

	[Rpc.Host]
	public static void RequestUnban( long steamId )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		if ( !BanList.Remove( steamId ) ) { Reply( caller, $"{steamId} не забанен" ); return; }
		Audit( caller, $"{caller?.DisplayName} разбанил {steamId}" );
	}

	[Rpc.Host]
	public static void RequestBanList()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var bans = BanList.Active.ToList();
		Reply( caller, bans.Count == 0 ? "Банов нет" : $"Банов: {bans.Count}" );
		foreach ( var ban in bans.Take( 30 ) )
			Reply( caller, ban.Describe() );
	}

	// ---------- replies ----------

	/// <summary>
	/// Host → one client: console + HUD message.
	/// </summary>
	static void Reply( Connection to, string message ) => Notify.Send( to, message );

	/// <summary>
	/// A staff action: written to the host's log and shown to the staff member who did it.
	/// </summary>
	static void Audit( Connection caller, string message )
	{
		// Notify already prints to the console of whoever receives it; don't print it twice on the host.
		if ( caller != Connection.Local ) Log.Info( $"[MilitaryRP] {message}" );
		Notify.Send( caller, message );
	}
}
