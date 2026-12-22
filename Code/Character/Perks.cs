namespace MilitaryRP;

/// <summary>
/// Perks: points come with character levels (one every <see cref="CharacterConfig.PerkPointsEveryLevels"/>),
/// the player spends them in the main menu (F1). Levels are stored in <see cref="PlayerRecord.Perks"/> on the host
/// and synced to everyone through <see cref="Soldier.PerkLevels"/>.
///
/// What each perk id does:
///   health  — + max health            regen   — + % regeneration speed
///   damage  — + % damage to players   head / torso / arms / legs — − % damage to that body part
///   stamina — + max stamina           spread  — − % spread of weapons issued from now on
///   aim     — + % aiming speed        recoil  — − % recoil
/// </summary>
public static class Perks
{
	static CharacterConfig Config => CharacterCatalog.Config;

	// ---------- reading (everywhere) ----------

	/// <summary>
	/// Total effect of a perk for this soldier: level × PerLevel. 0 when not taken.
	/// </summary>
	public static float Value( Soldier soldier, string id )
	{
		if ( !soldier.IsValid() ) return 0;

		var def = CharacterCatalog.GetPerk( id );
		return def is null ? 0 : def.PerLevel * Math.Min( soldier.PerkLevel( id ), def.MaxLevel );
	}

	public static int TotalPoints( int characterLevel )
	{
		var every = Config.PerkPointsEveryLevels;
		return every <= 0 ? 0 : Math.Max( 0, characterLevel ) / every;
	}

	public static int FreePoints( Soldier soldier )
		=> soldier.IsValid() ? TotalPoints( soldier.CharacterLevel ) - soldier.SpentPerkPoints : 0;

	public static float MaxHealth( Soldier soldier ) => WeaponCatalog.Combat.MaxHealth + Value( soldier, "health" );

	public static float MaxStamina( Soldier soldier ) => Config.Stamina.Max + Value( soldier, "stamina" );

	/// <summary>
	/// Share of the damage to this body part that armor and perks stop, 0..MaxProtection/100.
	/// </summary>
	public static float Protection( Soldier soldier, BodyPart part )
	{
		if ( !soldier.IsValid() ) return 0;

		var percent = CharacterCatalog.ArmorFor( soldier.UnitId ).Sum( x => x.Protection( part ) );
		percent += part switch
		{
			BodyPart.Head => Value( soldier, "head" ),
			BodyPart.Arms => Value( soldier, "arms" ),
			BodyPart.Legs => Value( soldier, "legs" ),
			_ => Value( soldier, "torso" ),
		};

		return Math.Clamp( percent, 0f, Config.MaxProtection ) / 100f;
	}

	// ---------- changing (client → host) ----------

	[Rpc.Host]
	public static void RequestUpgrade( string id )
	{
		var caller = Rpc.Caller;
		var soldier = Soldier.FindByConnection( caller );
		var record = soldier?.Record;
		if ( record is null ) return;

		var def = CharacterCatalog.GetPerk( id );
		if ( def is null ) return;

		record.Perks ??= new();
		record.Perks.TryGetValue( id, out var level );

		if ( level >= def.MaxLevel ) { Notify.Send( caller, $"«{def.Name}» уже на максимуме" ); return; }

		var free = TotalPoints( record.CharacterLevel ) - record.Perks.Values.Sum();
		if ( free <= 0 ) { Notify.Send( caller, "Нет свободных очков перков: они даются за уровни персонажа" ); return; }

		record.Perks[id] = level + 1;
		Apply( soldier );

		Notify.Send( caller, $"{def.Name}: уровень {level + 1} ({def.EffectText( level + 1 )})" );
		GameManager.Instance?.SaveSoldier( soldier );
	}

	[Rpc.Host]
	public static void RequestReset()
	{
		var caller = Rpc.Caller;
		var soldier = Soldier.FindByConnection( caller );
		var record = soldier?.Record;
		if ( record is null ) return;

		if ( record.Perks is not { Count: > 0 } ) { Notify.Send( caller, "Перки ещё не выбраны" ); return; }

		var price = Math.Max( 0, Config.PerkResetPrice );
		if ( record.Credits < price )
		{
			Notify.Send( caller, $"Сброс стоит {ProgressionCatalog.FormatMoney( price )}, не хватает денег" );
			return;
		}

		if ( price > 0 ) Progression.GiveMoney( soldier, -price, "за сброс перков", notify: false );

		Reset( soldier );
		Notify.Send( caller, price > 0 ? $"Перки сброшены (−{ProgressionCatalog.FormatMoney( price )})" : "Перки сброшены" );
	}

	/// <summary>
	/// Host: take all points back (free; used by the player's paid reset and by mrp_perkreset).
	/// </summary>
	public static void Reset( Soldier soldier )
	{
		var record = soldier?.Record;
		if ( !Networking.IsHost || record is null ) return;

		record.Perks = new();
		Apply( soldier );
		GameManager.Instance?.SaveSoldier( soldier );
	}

	/// <summary>
	/// Host: push the record's perks to clients and update max health.
	/// </summary>
	public static void Apply( Soldier soldier )
	{
		if ( !Networking.IsHost || !soldier.IsValid() ) return;

		soldier.ApplyProgress();
		soldier.GetComponent<SoldierHealth>()?.RefreshMaxHealth();
	}
}
