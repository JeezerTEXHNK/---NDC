namespace MilitaryRP;

/// <summary>
/// A place on the map that operations use. Put them in the scene; the host reads them when an operation starts.
/// </summary>
[Title( "Operation Point" ), Category( "Military RP" ), Icon( "flag" )]
public sealed class OperationPoint : Component
{
	public enum PointKind
	{
		/// <summary>Taken by the army one after another during an offensive.</summary>
		Capture,

		/// <summary>Where OPFOR soldiers appear.</summary>
		EnemySpawn,

		/// <summary>What OPFOR attacks when the base is being defended.</summary>
		BaseCore,

		/// <summary>Where the attackers of the base appear.</summary>
		BaseAttackSpawn,

		/// <summary>Where the field commander may hide.</summary>
		Commander,
	}

	[Property] public PointKind Kind { get; set; }
	[Property] public string Title { get; set; } = "Точка";

	/// <summary>
	/// Capture points are taken in this order.
	/// </summary>
	[Property] public int Order { get; set; }
	[Property] public float Radius { get; set; } = 500;

	public static List<OperationPoint> All( PointKind kind )
		=> (Game.ActiveScene?.GetAllComponents<OperationPoint>() ?? Enumerable.Empty<OperationPoint>())
			.Where( x => x.Kind == kind )
			.OrderBy( x => x.Order )
			.ToList();

	protected override void DrawGizmos()
	{
		Gizmo.Draw.Color = Kind switch
		{
			PointKind.Capture => Color.Yellow,
			PointKind.BaseCore => Color.Cyan,
			_ => Color.Red
		};
		Gizmo.Draw.LineCircle( Vector3.Zero, Vector3.Up, Radius );
		Gizmo.Draw.Text( Title, new Transform( Vector3.Up * 60f ) );
	}
}
