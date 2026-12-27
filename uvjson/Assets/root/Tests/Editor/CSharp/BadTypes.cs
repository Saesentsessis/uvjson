using System;
using System.Collections;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Attributes;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

#pragma warning disable CS0649, CS0414, CS0169, CS0108

namespace Saesentsessis.Tests.Editor.Json.Schema.CSharp
{
	/// <summary>Fields that no schema can be made for. None of the types is marked, because that would stop builds.</summary>
	public static class BadTypes
	{
		public class SkippedFields
		{
			public Dictionary<string, int> dictionary;
			public int? nullable;
			public decimal money;
			public DateTime date;
			public TimeSpan time;
			public Guid guid;
			public Uri uri;
			public object anything;
			public IList interfaceField;
			public AbstractType abstractType;
			public NotSerializable notSerializable;
			public (int, int) tuple;
			public KeyValuePair<int, int> pair;
			public HashSet<int> set;
			public List<List<int>> nestedLists;
			public int[][] jagged;
			public int[,] matrix;
			public List<int[]> listOfArrays;
			public TestTypes.LongEnum longEnum;
			public IntPtr pointer;
			public Action action;
			[SerializeField] private readonly int _readOnly;
			[field: SerializeField] public int GetOnly { get; }
		}

		public class UnsupportedFields
		{
			public Object unityObject;
			public GameObject gameObject;
			public Transform[] transforms;
			[SerializeReference] public AbstractType reference;
			public AnimationCurve curve;
			public Gradient gradient;
			public Matrix4x4 matrix;
			public Hash128 hash;
			public UnityEvent unityEvent;
		}

		[Serializable]
		public abstract class AbstractType
		{
			public int number;
		}

		public class NotSerializable
		{
			public int number;
		}

		public struct NotSerializableStruct
		{
			public int number;
		}

		[Serializable]
		public class Self
		{
			public Self self;
		}

		[Serializable]
		public class SelfThroughBase
		{
			[JsonOptional] public Derived derived;
		}

		[Serializable]
		public class Derived : SelfThroughBase
		{
			public int number;
		}

		[Serializable]
		public class EndlessA
		{
			public EndlessB b;
		}

		[Serializable]
		public class EndlessB
		{
			public EndlessA a;
		}

		public class SameNameBase
		{
			public int number;
		}

		public class SameName : SameNameBase
		{
			public int number;
		}

		public class BadLimits
		{
			[JsonRange(0, 256)] public byte tooWide;
			[JsonRange(-1, 5)] public uint belowZero;
			[JsonRange(-1, 5)] public ulong belowZeroOfUlong;
			[JsonRange(0, ulong.MaxValue)] public long aboveLong;
			[JsonRange(0, 1e20)] public ulong aboveUlong;
			[Range(0, 300)] public byte unityTooWide;
			[Min(-1)] public ushort unityBelowZero;
			[JsonRange(5, 1)] public int wrongWay;
			[JsonRange(5.0, 1.0)] public double wrongWayDecimal;
			[JsonRange(0.5, 2)] public int notWhole;
			[JsonRange(0, 1e39)] public float beyondFloat;
			[JsonRange(0, double.NaN)] public double notANumber;
			[JsonRange(0, double.PositiveInfinity)] public double infinite;
			[Range(0.2f, 0.8f)] public int nothingBetween;
			[JsonRange(0, 5)] public string rangeOfText;
			[JsonRange(0, 1)] public bool rangeOfFlag;
			[JsonLength(1)] public int lengthOfNumber;
			[JsonLength(1)] public List<int> lengthOfList;
			[JsonLength(-1, 5)] public string negativeLength;
			[JsonLength(5, 1)] public string wrongWayLength;
			[JsonUnique] public int uniqueNumber;
		}

		public class BadUnique
		{
			[JsonUnique] public List<TestTypes.ShopItem> withoutKey;
			[JsonUnique("name")] public List<TestTypes.ShopItem> unknownKey;
			[JsonUnique("point")] public List<TestTypes.Value> objectKey;
			[JsonUnique("id")] public List<int> keyOfNumbers;
		}

		public class Nested
		{
			public List<Holder> holders;
		}

		[Serializable]
		public class Holder
		{
			public DateTime date;
		}
	}
}
