namespace MilitaryRP;

/// <summary>
/// Weapon locker. A player walks up, presses Use (E) and receives every weapon from config/weapons.json
/// his unit and rank are allowed, with full ammo. Place as many as needed in the scene.
///
/// Needs a collider on the same GameObject (one is added from the model's bounds if missing).
/// </summary>
[Title( "Armory" ), Category( "Military RP" ), Icon( "inventory_2" )]
public sealed class Armory : Component, Component.IPressable
{
	/// <summary>
	/// Name shown when looking at it.
	/// </summary>
	[Property] public string Title { get; set; } = "Оружейная";

	/// <summary>
	/// Only hand out these weapon ids. Empty = everything the soldier is allowed.
	/// </summary>
	[Property] public List<string> WeaponIds { get; set; } = new();

	/// <summary>
	/// Only soldiers of these units may use it. Empty = everyone.
	/// </summary>
	[Property] public List<string> UnitIds { get; set; } = new();

	/// <summary>
	/// Seconds between two uses by the same player.
	/// </summary>
	[Property] public float Cooldown { get; set; } = 3f;

	const float MaxUseDistance = 200f;

	readonly Dictionary<Guid, TimeSince> _lastUse = new();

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

	// ---------- IPressable (runs on the pressing player's machine) ----------

	bool IPressable.CanPress( IPressable.Event e )
	{
		var soldier = e.Source?.GetComponent<Soldier>();
		return soldier.IsValid() && soldier.GetComponent<SoldierHealth>() is not { IsDead: true };
	}

	bool IPressable.Press( IPressable.Event e )
	{
		// Scene objects aren't necessarily network objects, so the request names the armory by its
		// GameObject id, which is the same on every machine (it comes from the scene file).
		RequestLoadout( GameObject.Id );
		return true;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		return new IPressable.Tooltip( Title, "inventory_2", "Получить снаряжение" );
	}

	// ---------- host ----------

	[Rpc.Host]
	static void RequestLoadout( Guid armoryId )
	{
		var armory = Game.ActiveScene?.Directory.FindByGuid( armoryId )?.GetComponent<Armory>();
		armory?.HandOut( Rpc.Caller );
	}

	void HandOut( Connection caller )
	{
		var soldier = Soldier.FindByConnection( caller );
		if ( !soldier.IsValid() ) return;

		if ( soldier.GetComponent<SoldierHealth>() is { IsDead: true } ) return;

		if ( soldier.WorldPosition.Distance( WorldPosition ) > MaxUseDistance )
			return;

		if ( _lastUse.TryGetValue( caller.Id, out var since ) && since < Cooldown )
			return;

		_lastUse[caller.Id] = 0;

		if ( UnitIds.Count > 0 && !UnitIds.Contains( soldier.UnitId ) )
		{
			Notify.Send( caller, "Эта оружейная не для вашего подразделения" );
			return;
		}

		var given = Loadout.GiveArmoryLoadout( soldier, WeaponIds );
		if ( given.Count == 0 )
		{
			Notify.Send( caller, "Для вашего подразделения и звания здесь ничего нет" );
			return;
		}

		Notify.Send( caller, $"Получено: {string.Join( ", ", given )}" );
		Log.Info( $"[MilitaryRP] {soldier} взял в оружейной: {string.Join( ", ", given )}" );
	}
}
