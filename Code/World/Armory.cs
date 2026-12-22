namespace MilitaryRP;

/// <summary>
/// Weapon locker. A player walks up and presses Use (E): a menu opens with the weapons of config/weapons.json,
/// where he takes, refills or hands in each one. Access rules (unit, rank) are checked by the host.
/// Place as many as needed in the scene.
///
/// Needs a collider on the same GameObject (one is added from the model's bounds if missing).
/// </summary>
[Title( "Armory" ), Category( "Military RP" ), Icon( "inventory_2" )]
public sealed class Armory : Component, Component.IPressable
{
	/// <summary>
	/// Name shown when looking at it and in the menu header.
	/// </summary>
	[Property] public string Title { get; set; } = "Оружейная";

	/// <summary>
	/// Only offer these weapon ids. Empty = every weapon in the config.
	/// </summary>
	[Property] public List<string> WeaponIds { get; set; } = new();

	/// <summary>
	/// Only soldiers of these units may use it. Empty = everyone.
	/// </summary>
	[Property] public List<string> UnitIds { get; set; } = new();

	/// <summary>
	/// How far from the locker the menu still works.
	/// </summary>
	public const float MaxUseDistance = 200f;

	/// <summary>
	/// Minimum seconds between two requests from the same player, against spam.
	/// </summary>
	const float ActionCooldown = 0.25f;

	readonly Dictionary<Guid, RealTimeSince> _lastAction = new();

	protected override void OnStart()
	{
		if ( GetComponent<Collider>() is not null ) return;

		var model = GetComponent<ModelRenderer>()?.Model;
		if ( model is null ) return;

		var bounds = model.Bounds;
		var box = AddComponent<BoxCollider>();
		box.Center = bounds.Center;
		box.Scale = bounds.Size;
		box.Static = true;
	}

	/// <summary>
	/// The weapons this locker offers, in config order.
	/// </summary>
	public IEnumerable<WeaponDefinition> Offered
		=> WeaponCatalog.Weapons.Where( x => WeaponIds.Count == 0 || WeaponIds.Contains( x.Id ) );

	/// <summary>
	/// Null when the soldier's unit may use this locker, otherwise the reason.
	/// </summary>
	public string CheckUnit( Soldier soldier )
	{
		if ( UnitIds.Count == 0 || UnitIds.Contains( soldier?.UnitId ) ) return null;
		return "Эта оружейная не для вашего подразделения";
	}

	public static Armory Find( Guid id ) => Game.ActiveScene?.Directory.FindByGuid( id )?.GetComponent<Armory>();

	// ---------- IPressable (runs on the pressing player's machine) ----------

	bool IPressable.CanPress( IPressable.Event e )
	{
		var soldier = e.Source?.GetComponent<Soldier>();
		return soldier.IsValid() && !soldier.IsRestrained && soldier.GetComponent<SoldierHealth>() is not { IsDead: true };
	}

	bool IPressable.Press( IPressable.Event e )
	{
		// Pressing E again closes the menu.
		if ( GameMenus.ArmoryId == GameObject.Id )
			GameMenus.CloseArmory();
		else
			GameMenus.OpenArmory( GameObject.Id );

		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		return new IPressable.Tooltip( Title, "inventory_2", "Открыть оружейную" );
	}

	// ---------- requests from the menu ----------
	// Scene objects aren't necessarily network objects, so requests name the armory by its GameObject id,
	// which is the same on every machine (it comes from the scene file).

	/// <summary>
	/// Take the weapon, or refill it if the soldier already has it.
	/// </summary>
	[Rpc.Host]
	public static void RequestTake( Guid armoryId, string weaponId )
	{
		Find( armoryId )?.Take( Rpc.Caller, weaponId );
	}

	/// <summary>
	/// Take and refill everything allowed.
	/// </summary>
	[Rpc.Host]
	public static void RequestTakeAll( Guid armoryId )
	{
		Find( armoryId )?.TakeAll( Rpc.Caller );
	}

	/// <summary>
	/// Hand the weapon back. An empty id hands back everything.
	/// </summary>
	[Rpc.Host]
	public static void RequestHandIn( Guid armoryId, string weaponId )
	{
		Find( armoryId )?.HandIn( Rpc.Caller, weaponId );
	}

	// ---------- host ----------

	/// <summary>
	/// The caller's soldier, if he may use the locker right now; null otherwise.
	/// </summary>
	Soldier Validate( Connection caller )
	{
		var soldier = Soldier.FindByConnection( caller );
		if ( !soldier.IsValid() ) return null;

		if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) return null;
		if ( soldier.IsRestrained ) return null;

		// Allow some slack: the player may have moved a bit since the menu was opened.
		if ( soldier.WorldPosition.Distance( WorldPosition ) > MaxUseDistance + 50f )
		{
			Notify.Send( caller, "Вы слишком далеко от оружейной" );
			return null;
		}

		if ( _lastAction.TryGetValue( caller.Id, out var since ) && since < ActionCooldown )
			return null;

		_lastAction[caller.Id] = 0;

		var unitError = CheckUnit( soldier );
		if ( unitError is not null )
		{
			Notify.Send( caller, unitError );
			return null;
		}

		return soldier;
	}

	/// <summary>
	/// Takes the weapon's price from the base's stock. OPFOR has its own supplies, and a full weapon costs nothing.
	/// </summary>
	static bool Pay( Soldier soldier, WeaponDefinition def )
	{
		var cost = SupplyCatalog.WeaponCost( def );
		if ( cost <= 0 || soldier.IsOpfor || !Loadout.NeedsSupply( soldier, def ) ) return true;
		if ( !BaseSupplies.HasAmmo( cost ) ) return false;

		BaseSupplies.TakeAmmo( cost );
		return true;
	}

	const string NoAmmoText = "На складе базы нет боеприпасов — нужен подвоз с тылового склада";

	void Take( Connection caller, string weaponId )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var def = Offered.FirstOrDefault( x => x.Id == weaponId );
		if ( def is null )
		{
			Notify.Send( caller, "Этого оружия здесь нет" );
			return;
		}

		var error = WeaponCatalog.CheckAccess( soldier, def );
		if ( error is not null )
		{
			Notify.Send( caller, error );
			return;
		}

		var had = Loadout.Weapons( soldier ).Any( x => x.WeaponId == def.Id );

		if ( !Pay( soldier, def ) )
		{
			Notify.Send( caller, NoAmmoText );
			return;
		}

		// Taking a rifle while holding another one swaps them: one weapon per slot.
		if ( !Loadout.Give( soldier, def, replace: true ) )
		{
			Notify.Send( caller, "Нет свободного слота — сдайте что-нибудь" );
			return;
		}

		Notify.Send( caller, had ? $"Пополнено: {def.Name}" : $"Получено: {def.Name}" );
		if ( !had ) Log.Info( $"[MilitaryRP] {soldier} взял в оружейной: {def.Name}" );
	}

	void TakeAll( Connection caller )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var refused = false;
		var given = Loadout.GiveArmoryLoadout( soldier, Offered.Select( x => x.Id ).ToList(), def =>
		{
			var paid = Pay( soldier, def );
			refused |= !paid;
			return paid;
		} );

		if ( refused ) Notify.Send( caller, NoAmmoText );

		if ( given.Count == 0 )
		{
			if ( refused ) return;

			Notify.Send( caller, "Для вашего подразделения и звания здесь ничего нет" );
			return;
		}

		Notify.Send( caller, $"Получено: {string.Join( ", ", given )}" );
		Log.Info( $"[MilitaryRP] {soldier} взял в оружейной: {string.Join( ", ", given )}" );
	}

	void HandIn( Connection caller, string weaponId )
	{
		var soldier = Validate( caller );
		if ( soldier is null ) return;

		var inventory = soldier.GetComponent<BaseInventoryComponent>();
		var weapons = Loadout.Weapons( soldier )
			.Where( x => string.IsNullOrEmpty( weaponId ) || x.WeaponId == weaponId )
			.ToArray();

		if ( weapons.Length == 0 )
		{
			Notify.Send( caller, "Нечего сдавать" );
			return;
		}

		var names = weapons.Select( x => x.DisplayName ).ToList();
		foreach ( var weapon in weapons )
			inventory.Remove( weapon );

		Notify.Send( caller, $"Сдано: {string.Join( ", ", names )}" );
		Log.Info( $"[MilitaryRP] {soldier} сдал в оружейную: {string.Join( ", ", names )}" );
	}
}
