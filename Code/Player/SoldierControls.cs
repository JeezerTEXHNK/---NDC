namespace MilitaryRP;

/// <summary>
/// Weapon selection keys for the local player: 1-6 pick a slot (pressing the same slot again lowers
/// the weapon), 0 lowers it, mouse wheel / mouse 4-5 cycle. Switching itself is routed through the host
/// by the engine inventory.
/// </summary>
[Title( "Soldier Controls" ), Category( "Military RP" ), Icon( "keyboard" )]
public sealed class SoldierControls : Component
{
	static readonly string[] SlotActions = { "Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6" };

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;

		var inventory = GetComponent<BaseInventoryComponent>();
		if ( !inventory.IsValid() ) return;

		if ( GetComponent<SoldierHealth>() is { IsDead: true } ) return;

		for ( int i = 0; i < SlotActions.Length; i++ )
		{
			if ( !Input.Pressed( SlotActions[i] ) ) continue;

			var item = inventory.GetSlot( i );
			if ( !item.IsValid() ) return;

			if ( inventory.ActiveItem == item )
				inventory.Switch( null, allowHolster: true );
			else
				inventory.Switch( item );

			return;
		}

		if ( Input.Pressed( "Slot0" ) )
		{
			inventory.Switch( null, allowHolster: true );
			return;
		}

		var wheel = Input.MouseWheel.y;
		if ( Input.Pressed( "SlotNext" ) || wheel < 0 ) Cycle( inventory, +1 );
		else if ( Input.Pressed( "SlotPrev" ) || wheel > 0 ) Cycle( inventory, -1 );
	}

	static void Cycle( BaseInventoryComponent inventory, int direction )
	{
		var items = inventory.Items.Where( x => x.Slot >= 0 ).OrderBy( x => x.Slot ).ToList();
		if ( items.Count == 0 ) return;

		var index = items.IndexOf( inventory.ActiveItem );
		index = index < 0
			? (direction > 0 ? 0 : items.Count - 1)
			: (index + direction + items.Count) % items.Count;

		inventory.Switch( items[index] );
	}
}
