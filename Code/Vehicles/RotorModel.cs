namespace MilitaryRP;

/// <summary>
/// Turns the rotors of a helicopter model. Sits next to its renderer.
///
/// Models with separate rotor bones: the bones are turned around the given pivots. Models where the rotor is
/// part of the body (<see cref="SplitRotor"/>): the mesh is taken apart when it is first shown. If that
/// doesn't work the model stays whole, with a still rotor.
/// Pivots are in the model's own units. Purely visual, every machine does it for itself.
/// </summary>
[Title( "Rotor Model" ), Category( "Military RP" ), Icon( "mode_fan" )]
public sealed class RotorModel : Component
{
	/// <summary>
	/// Main rotor, turns around the vertical axis.
	/// </summary>
	[Property] public string MainBone { get; set; }
	[Property] public Vector3 MainPivot { get; set; }

	/// <summary>
	/// Tail rotor, turns around the sideways axis.
	/// </summary>
	[Property] public string TailBone { get; set; }
	[Property] public Vector3 TailPivot { get; set; }

	/// <summary>
	/// The rotor is everything above this height within this distance of <see cref="MainPivot"/>.
	/// </summary>
	[Property] public bool SplitRotor { get; set; }
	[Property] public float SplitHeight { get; set; }
	[Property] public float SplitRadius { get; set; }

	const float MainDegreesPerSecond = 1500f;
	const float TailDegreesPerSecond = 2600f;

	static readonly Dictionary<string, (Model Body, Model Rotor)> _split = new();

	float _main;
	float _tail;
	ModelRenderer _body;
	ModelRenderer _rotor;
	bool _tried;

	protected override void OnPreRender()
	{
		if ( Application.IsDedicatedServer ) return;

		var vehicle = GetComponentInParent<Vehicle>();
		var renderer = GetComponent<ModelRenderer>();
		if ( !vehicle.IsValid() || !renderer.IsValid() || renderer.Model is null ) return;

		_main = (_main + MainDegreesPerSecond * vehicle.RotorSpeed * Time.Delta) % 360f;
		_tail = (_tail + TailDegreesPerSecond * vehicle.RotorSpeed * Time.Delta) % 360f;

		if ( SplitRotor )
			TurnSplit( renderer );
		else if ( renderer is SkinnedModelRenderer skinned )
			TurnBones( skinned );
	}

	void TurnBones( SkinnedModelRenderer renderer )
	{
		Turn( renderer, MainBone, MainPivot, Rotation.FromYaw( _main ) );
		Turn( renderer, TailBone, TailPivot, Rotation.FromPitch( _tail ) );
	}

	/// <summary>
	/// The bones of these models sit at the model's origin, so turning around a pivot also moves them.
	/// </summary>
	static void Turn( SkinnedModelRenderer renderer, string name, Vector3 pivot, Rotation rotation )
	{
		if ( string.IsNullOrEmpty( name ) ) return;

		var bone = renderer.Model.Bones.AllBones.FirstOrDefault( x => x.Name == name );
		if ( bone is null ) return;

		renderer.SetBoneTransform( bone, new Transform( pivot - rotation * pivot, rotation ) );
	}

	// ---------- models with the rotor in the body ----------

	void TurnSplit( ModelRenderer source )
	{
		if ( !_tried )
		{
			_tried = true;

			if ( Split( source.Model ) is { } parts )
			{
				_body = CreatePart( "Body (split)", parts.Body, Vector3.Zero );
				_rotor = CreatePart( "Rotor (split)", parts.Rotor, MainPivot );
			}
		}

		if ( !_body.IsValid() || !_rotor.IsValid() ) return;

		// The original stays as it is (it is what the network knows), just not drawn.
		if ( source.SceneObject.IsValid() ) source.SceneObject.RenderingEnabled = false;

		_body.Tint = source.Tint;
		_rotor.Tint = source.Tint;
		_rotor.LocalRotation = Rotation.FromYaw( _main );
	}

	ModelRenderer CreatePart( string name, Model model, Vector3 position )
	{
		var go = new GameObject( GameObject, true, name );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		go.LocalPosition = position;

		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = model;
		return renderer;
	}

	(Model Body, Model Rotor)? Split( Model model )
	{
		var key = model.ResourcePath ?? model.Name;
		if ( _split.TryGetValue( key, out var known ) ) return known.Body is null ? null : known;

		(Model Body, Model Rotor) result = default;

		try
		{
			result = BuildSplit( model );
		}
		catch ( Exception e )
		{
			Log.Warning( $"[MilitaryRP] Rotor of '{key}' can't be separated: {e.Message}" );
		}

		if ( result.Body is null ) Log.Info( $"[MilitaryRP] '{key}' is shown with a still rotor." );

		_split[key] = result;
		return result.Body is null ? null : result;
	}

	(Model Body, Model Rotor) BuildSplit( Model model )
	{
		var vertices = model.GetVertices();
		var indices = model.GetIndices();
		var materials = model.Materials;
		if ( vertices is null || indices is null || materials.Length == 0 ) return default;

		// One draw call per material, all on the same vertices; anything else isn't a model we know how to cut.
		var total = 0;
		for ( var draw = 0; draw < materials.Length; draw++ )
		{
			if ( model.GetBaseVertex( draw ) != 0 ) return default;
			total += model.GetIndexCount( draw );
		}

		if ( total != indices.Length ) return default;

		var body = Model.Builder;
		var rotor = Model.Builder;
		var rotorTriangles = 0;

		for ( var draw = 0; draw < materials.Length; draw++ )
		{
			var bodyPart = new Part();
			var rotorPart = new Part();
			var start = model.GetIndexStart( draw );
			var end = start + model.GetIndexCount( draw );

			for ( var i = start; i + 2 < end; i += 3 )
			{
				uint a = indices[i], b = indices[i + 1], c = indices[i + 2];

				if ( IsRotor( vertices[a].Position ) && IsRotor( vertices[b].Position ) && IsRotor( vertices[c].Position ) )
				{
					rotorPart.Add( vertices, a, b, c, MainPivot );
					rotorTriangles++;
				}
				else
				{
					bodyPart.Add( vertices, a, b, c, Vector3.Zero );
				}
			}

			if ( bodyPart.Build( materials[draw] ) is { } bodyMesh ) body.AddMesh( bodyMesh );
			if ( rotorPart.Build( materials[draw] ) is { } rotorMesh ) rotor.AddMesh( rotorMesh );
		}

		return rotorTriangles == 0 ? default : (body.Create(), rotor.Create());
	}

	bool IsRotor( Vector3 position )
		=> position.z >= SplitHeight && (position - MainPivot).WithZ( 0 ).Length <= SplitRadius;

	/// <summary>
	/// The triangles of one material that go into one of the two halves.
	/// </summary>
	sealed class Part
	{
		readonly List<Vertex> _vertices = new();
		readonly List<int> _indices = new();
		readonly Dictionary<uint, int> _map = new();

		public void Add( Vertex[] source, uint a, uint b, uint c, Vector3 origin )
		{
			_indices.Add( Map( source, a, origin ) );
			_indices.Add( Map( source, b, origin ) );
			_indices.Add( Map( source, c, origin ) );
		}

		int Map( Vertex[] source, uint index, Vector3 origin )
		{
			if ( _map.TryGetValue( index, out var known ) ) return known;

			var vertex = source[index];
			vertex.Position -= origin;
			vertex.Color = Color32.White;

			// The file has no tangents; any direction along the surface will do.
			var tangent = new Vector3( vertex.Tangent.x, vertex.Tangent.y, vertex.Tangent.z );
			if ( tangent.Length < 0.1f )
			{
				var side = MathF.Abs( vertex.Normal.z ) < 0.9f ? Vector3.Up : Vector3.Forward;
				tangent = vertex.Normal.Cross( side ).Normal;
				vertex.Tangent = new Vector4( tangent.x, tangent.y, tangent.z, -1f );
			}

			_vertices.Add( vertex );
			return _map[index] = _vertices.Count - 1;
		}

		public Mesh Build( Material material )
		{
			if ( _indices.Count == 0 ) return null;

			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( _vertices.Count, Vertex.Layout, _vertices );
			mesh.CreateIndexBuffer( _indices.Count, _indices );
			mesh.Bounds = BBox.FromPoints( _vertices.Select( x => x.Position ) );
			return mesh;
		}
	}
}
