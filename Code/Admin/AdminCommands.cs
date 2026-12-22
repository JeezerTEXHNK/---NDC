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

	[ConCmd( "mrp_awards" )]
	public static void ListAwards()
	{
		foreach ( var award in ProgressionCatalog.Awards )
		{
			var officers = award.OfficersCanGive ? ", могут вручать офицеры" : "";
			Log.Info( $"{award.Id} — {award.Name} (+{award.Xp} опыта, +{ProgressionCatalog.FormatMoney( award.Money )}){officers}" );
		}
	}

	/// <summary>
	/// mrp_award 53 courage "за штурм высоты"
	/// </summary>
	[ConCmd( "mrp_award" )]
	public static void AwardCmd( int number, string awardId, string reason = "" ) => RequestAward( number, awardId, reason );

	[ConCmd( "mrp_unaward" )]
	public static void UnawardCmd( int number, string awardId ) => RequestRevokeAward( number, awardId );

	/// <summary>
	/// mrp_duty 53 "Командир отделения"; mrp_duty 53 "" removes the position.
	/// </summary>
	[ConCmd( "mrp_duty" )]
	public static void DutyCmd( int number, string duty = "" ) => RequestDuty( number, duty );

	[ConCmd( "mrp_xp" )]
	public static void XpCmd( int number, int amount ) => RequestXp( number, amount );

	/// <summary>
	/// mrp_money 53 500 / mrp_money 53 -200
	/// </summary>
	[ConCmd( "mrp_money" )]
	public static void MoneyCmd( int number, int amount ) => RequestMoney( number, amount );

	[ConCmd( "mrp_setlevel" )]
	public static void SetLevelCmd( int number, int level ) => RequestSetLevel( number, level );

	/// <summary>
	/// mrp_arrest 53 900 "нарушение устава" — to the detention cell for 900 seconds (15 minutes).
	/// </summary>
	[ConCmd( "mrp_arrest" )]
	public static void ArrestCmd( int number, int seconds, string reason = "" ) => RequestArrest( number, seconds, reason );

	[ConCmd( "mrp_unarrest" )]
	public static void UnarrestCmd( int number ) => RequestRelease( number );

	[ConCmd( "mrp_uncuff" )]
	public static void UncuffCmd( int number ) => RequestUncuff( number );

	/// <summary>
	/// mrp_spectate 53 — watch a player (Esc to stop); mrp_spectate 0 stops.
	/// </summary>
	/// <summary>
	/// mrp_bot — a test bot in 501st; mrp_bot opfor — an enemy bot. mrp_bots_clear removes them.
	/// </summary>
	[ConCmd( "mrp_bot" )]
	public static void BotCmd( string unitId = "motor501" ) => RequestBot( unitId );

	[ConCmd( "mrp_bots_clear" )]
	public static void BotsClearCmd() => RequestClearBots();

	/// <summary>
	/// mrp_gag 53 600 — no chat for 10 minutes (only /a to the administration); mrp_gag 53 0 lifts it.
	/// </summary>
	/// <summary>
	/// mrp_perkreset 53 — give back all perk points of a player, free of charge.
	/// </summary>
	[ConCmd( "mrp_perkreset" )]
	public static void PerkResetCmd( int number ) => RequestPerkReset( number );

	/// <summary>
	/// mrp_tasks_reset 53 — new daily tasks for a player (the streak is kept).
	/// </summary>
	[ConCmd( "mrp_tasks_reset" )]
	public static void TasksResetCmd( int number ) => RequestTasksReset( number );

	[ConCmd( "mrp_gag" )]
	public static void GagCmd( int number, int seconds = 600 ) => RequestGag( number, seconds );

	/// <summary>
	/// mrp_mute 53 600 — no voice for 10 minutes, neither nearby nor on the radio; mrp_mute 53 0 lifts it.
	/// </summary>
	[ConCmd( "mrp_mute" )]
	public static void MuteCmd( int number, int seconds = 600 ) => RequestMute( number, seconds );

	/// <summary>
	/// mrp_clear_explosives — removes every C4, tripwire, flying grenade, rocket and smoke screen.
	/// </summary>
	[ConCmd( "mrp_clear_explosives" )]
	public static void ClearExplosivesCmd() => RequestClearExplosives();

	/// <summary>
	/// mrp_vehicles — vehicle types and what is on the map.
	/// </summary>
	[ConCmd( "mrp_vehicles" )]
	public static void ListVehicles()
	{
		foreach ( var def in VehicleCatalog.Config.Vehicles )
			Log.Info( $"{def.Id,-14} {def.Name} — на карте {Garage.ActiveCount( def.Id )} из {def.MaxActive}" );
	}

	/// <summary>
	/// mrp_vehicle ifv — a vehicle in front of you, without limits.
	/// </summary>
	[ConCmd( "mrp_vehicle" )]
	public static void VehicleCmd( string vehicleId = "pickup" ) => RequestVehicle( vehicleId );

	/// <summary>
	/// mrp_vehicle_fix — repairs, refuels and rearms the vehicle you sit in or the nearest one.
	/// </summary>
	[ConCmd( "mrp_vehicle_fix" )]
	public static void VehicleFixCmd() => RequestVehicleFix();

	/// <summary>
	/// mrp_vehicles_clear — removes every vehicle; people inside are let out.
	/// </summary>
	[ConCmd( "mrp_vehicles_clear" )]
	public static void VehiclesClearCmd() => RequestClearVehicles();

	[ConCmd( "mrp_spectate" )]
	public static void SpectateCmd( int number = 0 )
	{
		if ( number == 0 ) Spectator.Stop();
		else Spectator.Start( number );
	}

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

		var before = target.ToString();
		Transfer( target, unit, rank, service );

		Audit( caller, $"{caller?.DisplayName} изменил: {before} → {target}" );

		var targetConnection = target.OwnerConnection;
		if ( targetConnection is not null && targetConnection != caller )
			Notify.Send( targetConnection, $"Вы назначены: {target.DisplayTitle}" );
	}

	/// <summary>
	/// Why this conscript can't join the unit by himself, or null. Same answer on the client and the host.
	/// </summary>
	public static string CheckEnlist( Soldier soldier, UnitDefinition unit )
	{
		if ( unit is not { SelfEnlist: true } || !soldier.IsValid() || soldier.Unit is not { IsDefault: true } ) return "Набирают офицеры";
		if ( soldier.IsRestrained ) return "Сейчас нельзя";
		if ( soldier.CharacterLevel < unit.RequiredLevel ) return $"Нужен уровень {unit.RequiredLevel}";
		if ( unit.MaxMembers > 0 && Soldier.All.Count( x => x.UnitId == unit.Id ) >= unit.MaxMembers ) return "Мест нет";
		return Soldier.All.Any( x => !x.IsBot && x.UnitId == unit.Id && x.IsOfficer ) ? "Офицер в сети: обратитесь к нему" : null;
	}

	/// <summary>
	/// A conscript joins a unit that has no officers online.
	/// </summary>
	[Rpc.Host]
	public static void RequestEnlist( string unitId )
	{
		var soldier = Soldier.FindByConnection( Rpc.Caller );
		var unit = UnitCatalog.GetUnit( unitId );
		if ( soldier?.Record is null ) return;

		if ( CheckEnlist( soldier, unit ) is { } error )
		{
			Reply( Rpc.Caller, error );
			return;
		}

		Transfer( soldier, unit, UnitCatalog.GetStartRank( unit ), unit.HasServices ? unit.Services[0] : null );
		Notify.Send( Rpc.Caller, $"Вы зачислены: {soldier.DisplayTitle}. Оружие — в оружейной" );
		Log.Info( $"[MilitaryRP] {soldier} записался сам" );
	}

	/// <summary>
	/// Host: puts the soldier into the unit without any checks and saves him.
	/// </summary>
	static void Transfer( Soldier target, UnitDefinition unit, RankDefinition rank, ServiceDefinition service )
	{
		var record = target.Record;

		// A position belongs to a unit: it doesn't survive a transfer.
		if ( record.UnitId != unit.Id || record.ServiceId != service?.Id )
			record.Duty = null;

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
	}

	[Rpc.Host]
	public static void RequestKick( int number, string reason )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );

		// Kicking a bot just removes it.
		if ( target is { IsBot: true } )
		{
			GameManager.Instance?.RemoveBot( target );
			Audit( caller, $"{caller?.DisplayName} удалил бота {target}" );
			return;
		}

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

		if ( !Loadout.Give( target, weapon, replace: true ) ) { Reply( caller, "Не удалось выдать" ); return; }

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

	/// <summary>
	/// Null when <paramref name="caller"/> may manage this soldier as his commander
	/// (same unit, higher rank, officer), otherwise the reason.
	/// </summary>
	static string CheckCommander( Connection caller, Soldier target )
	{
		var officer = Soldier.FindByConnection( caller );
		if ( officer is null || !officer.IsOfficer ) return "Недостаточно прав";
		if ( officer == target ) return "Нельзя самому себе";
		if ( officer.UnitId != target.UnitId ) return "Только бойцам своего подразделения";
		if ( target.RankIndex >= officer.RankIndex ) return "Звание бойца не ниже вашего";
		return null;
	}

	[Rpc.Host]
	public static void RequestAward( int number, string awardId, string reason )
	{
		var caller = Rpc.Caller;
		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		var award = ProgressionCatalog.GetAward( awardId );
		if ( award is null ) { Reply( caller, $"Нет награды '{awardId}' (список: mrp_awards)" ); return; }

		if ( !AdminSystem.IsAdmin( caller ) )
		{
			if ( !award.OfficersCanGive ) { Reply( caller, "Эту награду вручает только администрация" ); return; }

			var error = CheckCommander( caller, target );
			if ( error is not null ) { Reply( caller, $"Отказано: {error}" ); return; }
		}

		var record = target.Record;
		if ( record.Awards.Any( x => x.Id == award.Id ) ) { Reply( caller, $"У {target.Nick} уже есть «{award.Name}»" ); return; }

		record.Awards.Add( new AwardRecord
		{
			Id = award.Id,
			Reason = string.IsNullOrWhiteSpace( reason ) ? null : reason.Trim(),
			GivenBy = caller?.DisplayName,
			GivenUtc = DateTime.UtcNow,
		} );

		target.ApplyProgress();
		Notify.Send( target.OwnerConnection, $"Вы награждены: «{award.Name}»" );
		Progression.GiveXp( target, award.Xp, "за награду" );
		Progression.GiveMoney( target, award.Money, "за награду" );
		GameManager.Instance?.SaveSoldier( target );

		var why = string.IsNullOrWhiteSpace( reason ) ? "" : $" ({reason.Trim()})";
		Audit( caller, $"{caller?.DisplayName} наградил {target}: «{award.Name}»{why}" );
	}

	[Rpc.Host]
	public static void RequestRevokeAward( int number, string awardId )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		if ( target.Record.Awards.RemoveAll( x => x.Id == awardId ) == 0 ) { Reply( caller, "У игрока нет такой награды" ); return; }

		target.ApplyProgress();
		GameManager.Instance?.SaveSoldier( target );

		var name = ProgressionCatalog.GetAward( awardId )?.Name ?? awardId;
		Audit( caller, $"{caller?.DisplayName} лишил {target} награды «{name}»" );
	}

	/// <summary>
	/// Position (должность). Commanders pick from the unit's list; administration may type anything.
	/// Empty = no position.
	/// </summary>
	[Rpc.Host]
	public static void RequestDuty( int number, string duty )
	{
		var caller = Rpc.Caller;
		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		duty = duty?.Trim() ?? "";
		if ( duty.Length > 64 ) duty = duty.Substring( 0, 64 );

		if ( !AdminSystem.IsAdmin( caller ) )
		{
			var error = CheckCommander( caller, target );
			if ( error is not null ) { Reply( caller, $"Отказано: {error}" ); return; }

			if ( duty.Length > 0 && !target.AvailablePositions.Contains( duty ) )
			{
				Reply( caller, "Такой должности нет в подразделении" );
				return;
			}
		}

		target.Record.Duty = duty.Length > 0 ? duty : null;
		target.Duty = target.Record.Duty;
		GameManager.Instance?.SaveSoldier( target );

		var text = duty.Length > 0 ? $"назначен на должность «{duty}»" : "снят с должности";
		Audit( caller, $"{target} {text} ({caller?.DisplayName})" );

		if ( target.OwnerConnection is { } connection && connection != caller )
			Notify.Send( connection, duty.Length > 0 ? $"Вы назначены на должность «{duty}»" : "Вы сняты с должности" );
	}

	[Rpc.Host]
	public static void RequestXp( int number, int amount )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( amount <= 0 ) { Reply( caller, "Укажите положительное количество (уровень меняет mrp_setlevel)" ); return; }

		Progression.GiveXp( target, amount, "от администрации" );
		Audit( caller, $"{caller?.DisplayName} выдал {amount} опыта → {target}" );
	}

	[Rpc.Host]
	public static void RequestMoney( int number, int amount )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		Progression.GiveMoney( target, amount, "от администрации" );
		Audit( caller, $"{caller?.DisplayName} изменил деньги {target} на {ProgressionCatalog.FormatMoney( amount )}, теперь {ProgressionCatalog.FormatMoney( target.Credits )}" );
	}

	[Rpc.Host]
	public static void RequestSetLevel( int number, int level )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		Progression.SetLevel( target, level );
		Audit( caller, $"{caller?.DisplayName} установил уровень {target.CharacterLevel} → {target}" );
	}

	[Rpc.Host]
	public static void RequestArrest( int number, int seconds, string reason )
	{
		var caller = Rpc.Caller;
		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		var error = Police.CheckArrest( caller, target, seconds );
		if ( error is not null ) { Reply( caller, $"Отказано: {error}" ); return; }

		var officer = Soldier.FindByConnection( caller );
		var by = officer?.ToString() ?? caller?.DisplayName ?? "консоль";
		Police.Arrest( target, seconds, reason, by );
		if ( officer != target ) DailyTasks.Count( officer, DailyTasks.Arrest );
		Audit( caller, $"{caller?.DisplayName} арестовал {target} на {Police.FormatTime( seconds )}: {target.ArrestReason}" );
	}

	[Rpc.Host]
	public static void RequestRelease( int number )
	{
		var caller = Rpc.Caller;
		if ( !CanPolice( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }
		if ( target.Record.ArrestSecondsLeft <= 0 ) { Reply( caller, $"{target.Nick} не под арестом" ); return; }

		Police.Release( target, caller?.DisplayName );
		Audit( caller, $"{caller?.DisplayName} освободил {target}" );
	}

	[Rpc.Host]
	public static void RequestUncuff( int number )
	{
		var caller = Rpc.Caller;
		if ( !CanPolice( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		Police.Uncuff( Soldier.FindByConnection( caller ), target );
	}

	[Rpc.Host]
	public static void RequestBot( string unitId )
	{
		var caller = Rpc.Caller;

		// In front of whoever asked, so it's easy to find.
		var admin = Soldier.FindByConnection( caller );
		var position = admin.IsValid() ? admin.WorldPosition + admin.WorldRotation.Forward * 80f : (Vector3?)null;

		SpawnBotFor( caller, unitId, position );
	}

	/// <summary>
	/// A bot where the event master is looking (radial menu → ОПФОР).
	/// </summary>
	[Rpc.Host]
	public static void RequestBotAt( string unitId, Vector3 position )
	{
		var caller = Rpc.Caller;
		var admin = Soldier.FindByConnection( caller );

		// Points far from the caller are not believed: put the bot in front of him instead.
		if ( admin.IsValid() && position.Distance( admin.WorldPosition ) > 6000f )
			position = admin.WorldPosition + admin.WorldRotation.Forward * 80f;

		SpawnBotFor( caller, unitId, position + Vector3.Up * 4f );
	}

	/// <summary>
	/// Computer-controlled OPFOR soldiers where the event master is looking: they guard that place.
	/// An empty type means a random mix.
	/// </summary>
	[Rpc.Host]
	public static void RequestNpc( string typeId, int count, Vector3 position )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var admin = Soldier.FindByConnection( caller );
		if ( admin.IsValid() && position.Distance( admin.WorldPosition ) > 6000f ) { Reply( caller, "Слишком далеко" ); return; }

		var placed = 0;
		for ( var i = 0; i < Math.Clamp( count, 1, 10 ); i++ )
		{
			var type = string.IsNullOrEmpty( typeId ) ? NpcCatalog.Random() : NpcCatalog.Get( typeId );
			var place = i == 0 ? position : Game.ActiveScene.NavMesh.GetRandomPoint( position, 200f ) ?? position;
			if ( NpcSoldier.Spawn( type, place, Game.Random.Float( 0f, 360f ), NpcSoldier.Orders.Guard, position ) is not null ) placed++;
		}

		if ( placed == 0 ) { Reply( caller, $"Не получилось: уже {NpcSoldier.AliveCount} бойцов из {NpcCatalog.Config.MaxAlive}" ); return; }
		Audit( caller, $"{caller?.DisplayName} поставил бойцов ОПФОР: {placed}" );
	}

	/// <summary>
	/// Removes the NPC soldiers. During an operation the operation decides, so it has to be stopped first.
	/// </summary>
	[Rpc.Host]
	public static void RequestClearNpcs()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }
		if ( Operation.Instance is { IsActive: true } ) { Reply( caller, "Идёт операция: сначала остановите её (F1 → Операции)" ); return; }

		var npcs = NpcSoldier.All.ToArray();
		foreach ( var npc in npcs ) GameManager.Instance?.RemoveBot( npc.Soldier );
		Audit( caller, $"{caller?.DisplayName} убрал бойцов ОПФОР: {npcs.Length}" );
	}

	static void SpawnBotFor( Connection caller, string unitId, Vector3? position )
	{
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		if ( UnitCatalog.GetUnit( unitId ) is null ) { Reply( caller, $"Нет подразделения '{unitId}' (список: mrp_units)" ); return; }

		var bot = GameManager.Instance?.SpawnBot( unitId );
		if ( bot is null ) { Reply( caller, "Не удалось создать бота" ); return; }

		if ( position is { } pos )
		{
			// Facing whoever asked.
			var admin = Soldier.FindByConnection( caller );
			var facing = admin.IsValid()
				? Rotation.LookAt( (admin.WorldPosition - pos).WithZ( 0 ) )
				: bot.WorldRotation;
			bot.TeleportTo( pos, facing );
		}

		Audit( caller, $"{caller?.DisplayName} создал бота {bot}" );
	}

	[Rpc.Host]
	public static void RequestPerkReset( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		Perks.Reset( target );
		Notify.Send( target.OwnerConnection, "Администрация сбросила ваши перки: очки можно распределить заново (F1)" );
		Audit( caller, $"{caller?.DisplayName} сбросил перки {target}" );
	}

	[Rpc.Host]
	public static void RequestTasksReset( int number )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsAdmin( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target?.Record is null || target.IsBot ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		DailyTasks.Reset( target );
		Notify.Send( target.OwnerConnection, "Администрация выдала вам новые задания на сегодня (F1 → Задания)" );
		Audit( caller, $"{caller?.DisplayName} сбросил задания {target}" );
	}

	[Rpc.Host]
	public static void RequestClearExplosives()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var removed = Explosives.ClearAll();
		Reply( caller, $"Убрано взрывчатки: {removed}" );
		Audit( caller, $"{caller?.DisplayName} убрал всю взрывчатку ({removed})" );
	}

	[Rpc.Host]
	public static void RequestVehicle( string vehicleId )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var def = VehicleCatalog.Get( vehicleId );
		if ( def is null ) { Reply( caller, $"Нет техники '{vehicleId}' (список: mrp_vehicles)" ); return; }

		var soldier = Soldier.FindByConnection( caller );
		if ( !soldier.IsValid() ) return;

		var facing = Rotation.FromYaw( soldier.WorldRotation.Yaw() );
		var place = new Transform( soldier.WorldPosition + facing.Forward * 280f + Vector3.Up * 20f, facing * Rotation.FromYaw( 90f ) );
		if ( !Vehicle.Spawn( def, place, null ).IsValid() ) { Reply( caller, "Не удалось создать технику" ); return; }

		Audit( caller, $"{caller?.DisplayName} создал технику: {def.Name}" );
	}

	[Rpc.Host]
	public static void RequestVehicleFix()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var soldier = Soldier.FindByConnection( caller );
		if ( !soldier.IsValid() ) return;

		var vehicle = VehicleSeat.Of( soldier )?.Vehicle ?? Vehicle.All
			.Where( x => !x.IsWrecked )
			.OrderBy( x => x.WorldPosition.Distance( soldier.WorldPosition ) )
			.FirstOrDefault();
		if ( !vehicle.IsValid() ) { Reply( caller, "Техники нет" ); return; }

		vehicle.Restore();
		Audit( caller, $"{caller?.DisplayName} восстановил технику: {vehicle.Title}" );
	}

	[Rpc.Host]
	public static void RequestClearVehicles()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var vehicles = Vehicle.All.ToArray();
		foreach ( var vehicle in vehicles ) vehicle.Remove();
		Audit( caller, $"{caller?.DisplayName} убрал всю технику ({vehicles.Length})" );
	}

	[Rpc.Host]
	public static void RequestGag( int number, int seconds )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null || target.SteamIdValue == 0 ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		seconds = Math.Max( seconds, 0 );
		ChatSystem.Gag( target.SteamIdValue, seconds );

		if ( seconds > 0 )
		{
			Notify.Send( target.OwnerConnection, $"Вам запрещено писать в чат на {Police.FormatTime( seconds )} (можно только /a)" );
			Audit( caller, $"{caller?.DisplayName} запретил чат {target} на {Police.FormatTime( seconds )}" );
		}
		else
		{
			Notify.Send( target.OwnerConnection, "Запрет чата снят" );
			Audit( caller, $"{caller?.DisplayName} снял запрет чата с {target}" );
		}
	}
	[Rpc.Host]
	public static void RequestMute( int number, int seconds )
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var target = Soldier.FindByNumber( number );
		if ( target is null || target.SteamIdValue == 0 ) { Reply( caller, $"Игрок {number:0000} не найден" ); return; }

		seconds = Math.Max( seconds, 0 );
		VoiceMutes.Set( target.SteamIdValue, seconds );

		if ( seconds > 0 )
		{
			Notify.Send( target.OwnerConnection, $"Администрация отключила вам микрофон на {Police.FormatTime( seconds )}" );
			Audit( caller, $"{caller?.DisplayName} отключил микрофон {target} на {Police.FormatTime( seconds )}" );
		}
		else
		{
			Notify.Send( target.OwnerConnection, "Микрофон снова включён" );
			Audit( caller, $"{caller?.DisplayName} вернул микрофон {target}" );
		}
	}


	[Rpc.Host]
	public static void RequestClearBots()
	{
		var caller = Rpc.Caller;
		if ( !AdminSystem.IsEventMaster( caller ) ) { Reply( caller, "Недостаточно прав" ); return; }

		var count = GameManager.Instance?.RemoveAllBots() ?? 0;
		Audit( caller, $"{caller?.DisplayName} удалил ботов: {count}" );
	}

	/// <summary>
	/// Administration, event masters and the military police.
	/// </summary>
	static bool CanPolice( Connection caller )
		=> AdminSystem.IsEventMaster( caller ) || (Soldier.FindByConnection( caller )?.IsPolice ?? false);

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
