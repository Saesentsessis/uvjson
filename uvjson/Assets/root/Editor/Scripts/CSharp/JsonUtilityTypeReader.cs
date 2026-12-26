using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Saesentsessis.Json.Schema.Attributes;
using Saesentsessis.Json.Schema.Authoring;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.CSharp
{
	/// <summary>
	/// Reads which JSON <see cref="JsonUtility"/> turns into a type without losing or changing a value. What it would skip without a word is an
	/// error here.
	/// </summary>
	internal sealed partial class JsonUtilityTypeReader
	{
		private const BindingFlags OwnFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

		private readonly Dictionary<Type, JsonObjectNode> _objects = new();
		private readonly List<string> _errors;

		// The fields of a type can be incomplete while it's being read, so keys are looked up at the end
		private readonly List<(JsonArrayNode Array, string Path)> _uniqueArrays = new();

		private JsonUtilityTypeReader(List<string> errors) => _errors = errors;

		/// <param name="errors">Gets every problem of the type and those it contains.</param>
		public static bool TryRead(Type type, List<string> errors, out JsonObjectNode root)
		{
			var errorCount = errors.Count;
			var reader = new JsonUtilityTypeReader(errors);

			root = reader.CheckRoot(type) ? reader.ReadObject(type, NameOf(type)) : null;

			if (errors.Count == errorCount)
				reader.CheckUniqueKeys();

			if (errors.Count == errorCount)
				reader.CheckForEndlessDocuments(root);

			return errors.Count == errorCount;
		}

		/// <summary>The name of a type as it is written in C#, without its namespace.</summary>
		public static string NameOf(Type type)
		{
			if (type.IsArray)
				return $"{NameOf(type.GetElementType())}[{new string(',', type.GetArrayRank() - 1)}]";

			if (type.IsGenericType == false)
				return type.Name;

			var builder = new StringBuilder(type.Name);
			var tick = type.Name.IndexOf('`');

			// A type nested in a generic one has its arguments, but not in its name
			if (tick >= 0)
				builder.Length = tick;

			var separator = '<';

			foreach (var argument in type.GetGenericArguments())
			{
				builder.Append(separator).Append(NameOf(argument));
				separator = ',';
			}

			return builder.Append('>').ToString();
		}

		private void AddError(string path, string message) => _errors.Add($"{path}: {message}");

		#region Types

		private bool CheckRoot(Type type)
		{
			var problem = FindProblem(type, true);

			if (problem != null)
				AddError(NameOf(type), problem);

			return problem == null;
		}

		private JsonObjectNode ReadObject(Type type, string path)
		{
			if (_objects.TryGetValue(type, out var node))
			{
				node.UseCount++;
				return node;
			}

			node = new JsonObjectNode(type);
			_objects.Add(type, node);

			if (UnityValueShapes.TryGet(type, out var element, out var names))
			{
				if (UnityValueShapes.NeedsVersion(type))
					node.Fields.Add(new JsonTypeField { Name = UnityValueShapes.VersionKey, Node = new JsonValueNode("#string(min: 1)") });

				foreach (var name in names)
					node.Fields.Add(new JsonTypeField { Name = name, Node = ReadValue(element, null, $"{path}.{name}", false) });
			}
			else
			{
				ReadFields(node, type, path);
			}

			return node;
		}

		/// <param name="field">The field that the value belongs to, or null inside Unity's own types.</param>
		/// <returns>Null after an error.</returns>
		private JsonTypeNode ReadValue(Type type, FieldInfo field, string path, bool isElement)
		{
			if (isElement == false && TryGetElementType(type, out var elementType))
				return ReadArray(elementType, field, path);

			if (field != null && CheckAttributes(type, field, path, isElement) == false)
				return null;

			// Of an enum it's the code of the underlying type
			switch (Type.GetTypeCode(type))
			{
				case TypeCode.Boolean:
					return new JsonValueNode(JsonSchemaTextWriter.BooleanTag);
				case TypeCode.String:
					return ReadString(field, path);
				case TypeCode.Single:
				case TypeCode.Double:
					return ReadDecimal(type, field, path);
				case TypeCode.Int64 when type.IsEnum:
				case TypeCode.UInt64 when type.IsEnum:
					AddError(path, $"JsonUtility skips enums of 64 bits, such as {NameOf(type)}. {LeaveOutHint}");
					return null;
				case TypeCode.Char:
				case TypeCode.SByte:
				case TypeCode.Byte:
				case TypeCode.Int16:
				case TypeCode.UInt16:
				case TypeCode.Int32:
				case TypeCode.UInt32:
				case TypeCode.Int64:
				case TypeCode.UInt64:
					return ReadWholeNumber(type, field, path);
			}

			var problem = FindProblem(type, false);

			if (problem == null)
				return ReadObject(type, path);

			AddError(path, $"{problem} {LeaveOutHint}");
			return null;
		}

		private JsonTypeNode ReadArray(Type elementType, FieldInfo field, string path)
		{
			if (TryGetElementType(elementType, out _))
			{
				AddError(path, $"JsonUtility skips lists of lists. Put the inner list in a class of its own, or: {LeaveOutHint}");
				return null;
			}

			var element = ReadValue(elementType, field, path + "[]", true);

			if (element == null)
				return null;

			var array = new JsonArrayNode(element);
			var unique = field.GetCustomAttribute<JsonUniqueAttribute>();

			if (unique == null)
				return array;

			array.IsUnique = true;
			array.UniqueKey = unique.Key;
			_uniqueArrays.Add((array, path));

			return array;
		}

		private static bool TryGetElementType(Type type, out Type elementType)
		{
			elementType = null;

			if (type.IsArray && type.GetArrayRank() == 1)
				elementType = type.GetElementType();
			else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
				elementType = type.GetGenericArguments()[0];

			return elementType != null;
		}

		/// <summary>Why JsonUtility can't read a type as an object, or null if it can.</summary>
		private static string FindProblem(Type type, bool isRoot)
		{
			var name = NameOf(type);

			if (type.ContainsGenericParameters)
				return "a schema needs a closed type. Name one on the assembly: " +
				       $"[assembly: JsonSchema(typeof({name.Substring(0, Math.Max(name.IndexOf('<'), 0))}<...>))].";

			// Of Unity's own types it reads some, such as Vector3, and nothing at all of others, such as Rect
			if (isRoot && (type.IsPrimitive || type.IsEnum || type == typeof(string) || TryGetElementType(type, out _) ||
			               UnityValueShapes.TryGet(type, out _, out _)))
				return "JsonUtility reads only a class or struct of yours as a whole document. Put it in a field of one.";

			if (typeof(UnityEngine.Object).IsAssignableFrom(type))
				return isRoot
					? "JsonUtility.FromJson can't make Unity objects."
					: $"a reference to a Unity object ({name}) is an instance ID in JSON, which means nothing outside the running game.";

			if (type.IsInterface || type.IsAbstract || type == typeof(object) || typeof(Delegate).IsAssignableFrom(type))
				return $"JsonUtility can't make {(type.IsInterface ? "an interface" : "this type")} ({name}).";

			if (type.IsArray || type.IsPointer || type.IsPrimitive || JsonSchemaCatalog.IsFromSystem(type))
				return $"JsonUtility skips {name}.";

			if (UnityValueShapes.TryGet(type, out _, out _))
				return null;

			// Those that JsonUtility reads have a layout that belongs to Unity, and changes with it
			if (type.Assembly.GetName().Name.StartsWith("UnityEngine", StringComparison.Ordinal) && type.Namespace is { } space &&
			    space.StartsWith("UnityEngine", StringComparison.Ordinal))
				return $"{name} isn't supported.";

			return isRoot || type.IsSerializable ? null : $"JsonUtility skips {name}, because it isn't [Serializable].";
		}

		#endregion

		#region Fields

		private const string LeaveOutHint = "[NonSerialized] leaves the field out.";

		private void ReadFields(JsonObjectNode node, Type type, string path)
		{
			var hierarchy = new Stack<Type>();

			for (var current = type; current != null && JsonSchemaCatalog.IsFromSystem(current) == false; current = current.BaseType)
				hierarchy.Push(current);

			// Base classes first
			foreach (var current in hierarchy)
			{
				var fields = current.GetFields(OwnFields);

				// In the order of the source, which GetFields doesn't promise
				Array.Sort(fields, static (left, right) => left.MetadataToken.CompareTo(right.MetadataToken));

				foreach (var field in fields)
					ReadField(node, field, $"{path}.{field.Name}");
			}
		}

		private void ReadField(JsonObjectNode node, FieldInfo field, string path)
		{
			if (field.IsNotSerialized)
				return;

			if (field.IsDefined(typeof(SerializeReference), false))
			{
				AddError(path, $"[SerializeReference] fields refer to other parts of the JSON by ids. {LeaveOutHint}");
				return;
			}

			var isMarked = field.IsDefined(typeof(SerializeField), false);

			if (field.IsPublic == false && isMarked == false)
				return;

			if (field.IsInitOnly)
			{
				if (isMarked)
					AddError(path, "JsonUtility skips readonly fields, and properties without a setter.");

				return;
			}

			var type = field.FieldType;

			if (type.IsClass && field.DeclaringType!.IsAssignableFrom(type))
			{
				AddError(path, $"JsonUtility skips a field that has the type of its own class. A List<{NameOf(type)}> works. {LeaveOutHint}");
				return;
			}

			if (node.TryGetField(field.Name, out _))
			{
				AddError(path, $"a base class has a field of this name too, and JSON has only one value for both. {LeaveOutHint}");
				return;
			}

			node.Fields.Add(new JsonTypeField
			{
				Name = field.Name,
				Node = ReadValue(type, field, path, false),
				IsOptional = field.IsDefined(typeof(JsonOptionalAttribute), false),
				IsNullable = field.IsDefined(typeof(JsonNullableAttribute), false)
			});
		}

		#endregion

		#region Checks of the whole type

		private void CheckUniqueKeys()
		{
			foreach (var (array, path) in _uniqueArrays)
			{
				if (array.Element is not JsonObjectNode element)
				{
					if (array.UniqueKey != null)
						AddError(path, $"the elements have no field \"{array.UniqueKey}\". Use [JsonUnique] without a name.");

					continue;
				}

				if (array.UniqueKey == null)
				{
					AddError(path, "objects can't be compared as a whole. Name one of their fields: [JsonUnique(\"id\")].");
					continue;
				}

				if (element.TryGetField(array.UniqueKey, out var key) == false)
					AddError(path, $"{NameOf(element.Type)} has no field \"{array.UniqueKey}\" in JSON.");
				else if (key.Node is not JsonValueNode { CanBeUniqueKey: true })
					AddError(path, $"only numbers and strings can be compared, and {NameOf(element.Type)}.{array.UniqueKey} is neither.");
			}
		}

		// Types that need each other through required fields. A list can be empty, so it ends the circle
		private void CheckForEndlessDocuments(JsonObjectNode root)
		{
			var states = new Dictionary<JsonObjectNode, bool>();

			foreach (var node in _objects.Values)
				Visit(node, new List<string>());

			return;

			void Visit(JsonObjectNode node, List<string> path)
			{
				if (states.TryGetValue(node, out var isDone))
				{
					if (isDone == false)
						AddError(NameOf(root.Type), $"no document could ever end: {string.Join(" -> ", path)} -> {NameOf(node.Type)}. " +
						                            "Mark one of these fields [JsonOptional] or [JsonNullable].");

					return;
				}

				states[node] = false;

				foreach (var field in node.Fields)
				{
					if (field.IsOptional || field.IsNullable || field.Node is not JsonObjectNode next)
						continue;

					path.Add($"{NameOf(node.Type)}.{field.Name}");
					Visit(next, path);
					path.RemoveAt(path.Count - 1);
				}

				states[node] = true;
			}
		}

		#endregion
	}
}
