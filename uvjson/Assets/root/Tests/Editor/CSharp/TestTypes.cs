using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Attributes;
using Unity.Mathematics;
using UnityEngine;

[assembly: JsonSchema(typeof(Saesentsessis.Tests.Editor.Json.Schema.CSharp.TestTypes.Document<Saesentsessis.Tests.Editor.Json.Schema.CSharp.TestTypes.ShopConfig>))]

#pragma warning disable CS0649, CS0414, CS0169 // Fields that only JsonUtility writes or reads

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>
	/// Types that a schema can be made from. Few of them are marked: the menu command lists marked types also in projects that include these tests.
	/// </summary>
	public static class TestTypes
	{
		// The one from docs/dev/CSharpSchemas.md
		[Serializable, JsonSchema]
		public class ShopConfig
		{
			public int version;
			[JsonRange(0, 100)] public int discountPercent;
			[JsonLength(min: 1)] public string currency = "USD";
			[JsonOptional, JsonNullable] public string banner;
			public List<ShopItem> items;
		}

		[Serializable]
		public class ShopItem
		{
			public string id;
			public float price;
		}

		[Serializable]
		public class Document<T>
		{
			public string configVersion;
			public T data;
		}

		// Not [Serializable], which JsonUtility needs only of the types of fields
		public class Numbers
		{
			public sbyte i8;
			public byte u8;
			public short i16;
			public ushort u16;
			public int i32;
			public uint u32;
			public long i64;
			public ulong u64;
			public char character;
			public float single;
			public double real;
			public bool flag;
			public string text;
			public Rarity rarity;
			public ByteEnum byteEnum;
			public KeyCode keyCode;
		}

		public enum Rarity { Common, Rare = 4, Lost = -1 }

		public enum ByteEnum : byte { A = 1 }

		public enum LongEnum : long { A }

		public class Lists
		{
			public int[] ints;
			public List<byte> bytes;
			public float[] floats;
			public List<double> doubles;
			public string[] texts;
			public List<bool> flags;
			public Rarity[] enums;
			public ShopItem[] items;
			public List<Value> values;
			public Vector3[] points;
		}

		[Serializable]
		public struct Value
		{
			public int number;
			public Point point;
		}

		[Serializable]
		public struct Point
		{
			public int x;
			public int y;
		}

		public class UnityTypes
		{
			public Vector2 vector2;
			public Vector3 vector3;
			public Vector4 vector4;
			public Quaternion rotation;
			public Color color;
			public Color32 color32;
			public Rect rect;
			public Vector2Int vector2Int;
			public Vector3Int vector3Int;
			public RectInt rectInt;
			public Bounds bounds;
			public BoundsInt boundsInt;
			public LayerMask layers = -1;
		}

		public class MathematicsTypes
		{
			public float3 position;
			public int2 cell;
			public quaternion rotation;
			public float2x2 matrix;
			public bool3 flags;
			public uint4 mask;
			public double2 big;
		}

		public class Base
		{
			public int fromBase;
			[SerializeField] private int hiddenInBase = 1;
			private int _notInJson;
			protected int _alsoNotInJson;
		}

		public class Members : Base
		{
			public const int Constant = 1;
			public static int Static;
			public readonly int ReadOnly = 2;
			[NonSerialized] public int NotSerialized;
			[SerializeField] protected int marked;
			[SerializeField] internal string own;
			[HideInInspector] public int hidden;
			[field: SerializeField] public int Automatic { get; private set; }
			public int NotAField { get; set; }
			public Empty empty;
			private Dictionary<int, int> _notPublic;
			public event Action Changed;
		}

		[Serializable]
		public class Empty
		{
		}

		[Serializable]
		public class Tree
		{
			public int value;
			public List<Tree> children;
		}

		[Serializable]
		public class First
		{
			public int number;
			[JsonOptional] public Second second;
		}

		[Serializable]
		public class Second
		{
			public int number;
			[JsonOptional, JsonNullable] public First first;
		}

		public class GenericFields
		{
			public Document<int> number;
			public Document<List<string>> texts;
			public Document<Point> point;
			public Document<Point> samePoint;
		}

		public class Limits
		{
			[JsonRange(-5, 5)] public int whole;
			[JsonRange(-5, 5)] public float wholeLimitsOfFloat;
			[JsonRange(0.1, 0.3)] public float single = 0.2f;
			[JsonRange(0.1, 0.3)] public double real = 0.2;
			[Range(0.1f, 0.3f)] public float unitySingle = 0.2f;
			[Range(0.1f, 0.3f)] public double unityReal = 0.2;
			[Range(-1.5f, 2.5f)] public int unityWhole;
			[Range(0, int.MaxValue)] public int unityLarge;
			[Min(3)] public int minimum = 3;
			[Min(0.1f)] public float singleMinimum = 1;
			[Min(1), Range(0, 9)] public byte both = 5;
			[Range(0, 50), JsonRange(0, 5)] public int ours;
			[JsonRange(long.MinValue, long.MaxValue)] public long everything;
			[JsonRange(0, 1ul << 63)] public ulong unsigned;
			[JsonRange(5, 9)] public ulong unsignedSmall = 5;
			[JsonRange(1e18, 1e19)] public ulong unsignedReal = 1000000000000000000;
			[Min(3)] public ulong unsignedMinimum = 3;
			[JsonRange(1, 3)] public List<int> listed;
			[JsonRange(1, 3)] public Rarity rarity = (Rarity)1;
			[JsonLength(max: 3)] public string shortText;
			[JsonLength(2, 3)] public string[] texts;
		}

		public class Unique
		{
			[JsonUnique] public List<int> numbers;
			[JsonUnique] public string[] texts;
			[JsonUnique("id")] public List<ShopItem> items;
			[JsonUnique("x")] public Vector2Int[] cells;
			[JsonUnique("value")] public List<Tree> trees;
		}

		public class Optional
		{
			[JsonOptional] public int number;
			[JsonOptional] public Point point;
			[JsonOptional] public List<int> list;
			[JsonNullable] public string text;
			[JsonNullable] public List<int> nullableList;
			[JsonNullable] public Point nullablePoint;
			[JsonOptional, JsonNullable] public double both;
		}

		public class PascalDocument
		{
			public Document<Document<ShopConfig>> Nested;
			public Point Punkt;
			public Point Zweiter;
		}
	}
}
