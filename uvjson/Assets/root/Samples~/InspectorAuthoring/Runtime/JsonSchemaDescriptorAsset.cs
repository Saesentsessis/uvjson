using System;
using System.Collections.Generic;
using System.Threading;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == FALSE
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema
{
	[CreateAssetMenu(fileName = "New JSON Schema", menuName = "Saesentsessis/uvjson/Schema Asset")]
	public class JsonSchemaDescriptorAsset : JsonSchemaDescriptor, ISerializationCallbackReceiver
	{
#if UVJSON_MACKYSOFT
		[SerializeReference, SubclassSelector]
#else
		[SerializeReference, SubclassPicker]
#endif
		private IJsonSchemaNode root;

#if UNITY_EDITOR
		[NonSerialized] private Dictionary<int, string> _nodeNameMap;
		[NonSerialized] private Dictionary<int, string> _propertyNameMap;

		private static int _changeCount;
#endif
		
		[NonSerialized] private NativeJsonSchema _runtimeSchema;
		
#if UNITY_EDITOR
		public IReadOnlyDictionary<int, string> NodeNameMap => _nodeNameMap;
		public IReadOnlyDictionary<int, string> PropertyNameMap => _propertyNameMap;

		/// <summary>Goes up whenever any of these assets changes, or drops its compiled schema.</summary>
		public static int ChangeCount => _changeCount;

		/// <summary>Goes up each time this schema is compiled.</summary>
		public int CompileCount { get; private set; }
#endif
		
		public override bool IsRuntimeSchemaCreated => _runtimeSchema.IsCreated;
		
		public IJsonSchemaNode Root => root;
		
		public override ref readonly NativeJsonSchema RuntimeSchema
		{
			get
			{
				EnsureSchemaCreated();
				
				return ref _runtimeSchema;
			}
		}

		/// <summary>
		/// Why the schema can't be compiled: a value without a type, a key that an object declares twice, limits that contradict each other, or
		/// references that lead nowhere, also in the assets it refers to. <see cref="RuntimeSchema"/> throws an <see cref="ArgumentException"/> with the same text.
		/// </summary>
		public bool TryGetError(out string error)
		{
			return JsonSchemaNodeCompiler.TryFindError(root, out error);
		}

		private void OnDisable()
		{
			DisposeSchema();
		}
		
		private void OnDestroy()
		{
			DisposeSchema();
		}

		[ContextMenu(nameof(EnsureSchemaCreated))]
		private void EnsureSchemaCreated()
		{
#if UNITY_6000_0_OR_NEWER
			const Allocator allocator = Allocator.Domain;
#else
			const Allocator allocator = Allocator.Persistent;
#endif
			
			if (_runtimeSchema.IsCreated)
				return;

			if (TryGetError(out var error))
				throw new ArgumentException($"JSON schema \"{name}\": {error}");

#if UNITY_6000_0_OR_NEWER
			var entityId = GetEntityId();
#else
			var entityId = GetInstanceID();
#endif
			
#if UNITY_EDITOR
			using var entityNodeMap = new NativeHashMap<EntityId, int>(4, Allocator.Temp);
			
			_runtimeSchema = JsonSchemaNodeCompiler.Compile(root, entityId, allocator, entityNodeMap);
			CompileCount++;

			_nodeNameMap ??= new Dictionary<int, string>();
			_propertyNameMap ??= new Dictionary<int, string>();
			
			_nodeNameMap.Clear();
			_propertyNameMap.Clear();
			
			if (string.IsNullOrEmpty(DisplayName) == false && entityNodeMap.TryGetValue(entityId, out var rootIndex))
				_nodeNameMap.Add(rootIndex, DisplayName);
			
			CollectNodeAndPropertyNames(root, _nodeNameMap, _propertyNameMap, entityNodeMap);
#else
			_runtimeSchema = JsonSchemaNodeCompiler.Compile(root, entityId, allocator);
#endif
		}

#if UNITY_EDITOR
		private static void CollectNodeAndPropertyNames(IJsonSchemaNode node,
			Dictionary<int, string> nodeNameMap,
			Dictionary<int, string> propertyNameMap,
			NativeHashMap<EntityId, int> entityNodeMap)
		{
			switch (node)
			{
				case JsonObjectSchema objectSchema:
					foreach (var property in objectSchema.Required)
					{
						Push(property);
						CollectNodeAndPropertyNames(property.Value, nodeNameMap, propertyNameMap, entityNodeMap);
					}

					foreach (var property in objectSchema.Optional)
					{
						Push(property);
						CollectNodeAndPropertyNames(property.Value, nodeNameMap, propertyNameMap, entityNodeMap);
					}
					break;
				case JsonArraySchema arraySchema:
					CollectNodeAndPropertyNames(arraySchema.Element, nodeNameMap, propertyNameMap, entityNodeMap);
					break;
				case JsonReferenceSchema referenceSchema:
					if (referenceSchema.Reference == null)
						break;

#if UNITY_6000_0_OR_NEWER
					var entityId = referenceSchema.Reference.GetEntityId();
#else
					var entityId = referenceSchema.Reference.GetInstanceID();
#endif
					
					if (entityNodeMap.TryGetValue(entityId, out var nodeIndex) == false)
						break;
					
					if (nodeNameMap.TryAdd(nodeIndex, referenceSchema.Reference.DisplayName) == false)
						break;

					if (referenceSchema.Reference is JsonSchemaDescriptorAsset container)
						CollectNodeAndPropertyNames(container.Root, nodeNameMap, propertyNameMap, entityNodeMap);

					break;
				default:
					return;
			}
			return;
			
			void Push(JsonSchemaProperty property)
			{
				var hash = 0;
				
				if (string.IsNullOrEmpty(property.Key) == false)
					hash = StringUtils.CalculateFNV1aHash(property.Key);
				
				propertyNameMap.TryAdd(hash, property.Key);
			}
		}

		public void ResetSchema()
		{
			DisposeSchema();
			EnsureSchemaCreated();
		}
#endif
		
		[ContextMenu(nameof(DisposeSchema))]
		private void DisposeSchema()
		{
			_runtimeSchema.Dispose();

#if UNITY_EDITOR
			// Assets can be loaded on another thread
			Interlocked.Increment(ref _changeCount);
#endif
		}

		private void Reset()
		{
			DisposeSchema();
		}

		public void OnBeforeSerialize()
		{
			// Noop
		}

		public void OnAfterDeserialize()
		{
			DisposeSchema();
		}
	}
}