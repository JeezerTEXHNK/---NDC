namespace MilitaryRP;

/// <summary>
/// A place where a supply truck is loaded (rear depot) or unloaded (the base's warehouse).
/// Put them in the scene; the truck does the rest, see Vehicle.Cargo.cs.
/// </summary>
[Title( "Supply Point" ), Category( "Military RP" ), Icon( "local_shipping" )]
public sealed class SupplyPoint : Component
{
	public enum PointKind { Load, Unload }

	[Property] public PointKind Kind { get; set; }
	[Property] public string Title { get; set; } = "Склад";
	[Property] public float Radius { get; set; } = 350;

	public static IEnumerable<SupplyPoint> All
		=> Game.ActiveScene?.GetAllComponents<SupplyPoint>() ?? Enumerable.Empty<SupplyPoint>();

	/// <summary>
	/// The point a vehicle standing here can use, or null.
	/// </summary>
	public static SupplyPoint At( Vector3 position )
		=> All.FirstOrDefault( x => x.WorldPosition.WithZ( 0 ).Distance( position.WithZ( 0 ) ) <= x.Radius );

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Kind == PointKind.Load ? Color.Orange : Color.Green;
		Gizmo.Draw.LineCircle( Vector3.Zero, Vector3.Up, Radius );
		Gizmo.Draw.Text( Title, new Transform( Vector3.Up * 60f ) );
	}
}