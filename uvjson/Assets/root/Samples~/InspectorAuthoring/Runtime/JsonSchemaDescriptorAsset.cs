using System;
using System.Collections.Generic;
using Saesentsessis.Json.Schema.Authoring;
using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Utils;
using Unity.Collections;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER == FALSE
using EntityId = System.Int32;
#endif

namespace Saesentsessis.Json.Schema
{
	[CreateAssetMenu(fileName = "New JSON Schema", menuName = "Saesentsessis/JsonSchema/Schema Asset")]
	public class JsonSchemaDescriptorAsset : JsonSchemaDescriptor, ISerializationCallbackReceiver
	{
		[SerializeReference, SubclassSelector] private IJsonSchemaNode root;

#if UNITY_EDITOR
		[NonSerialized] private Dictionary<int, string> _nodeNameMap;
		[NonSerialized] private Dictionary<int, string> _propertyNameMap;
#endif
		
		[NonSerialized] private NativeJsonSchema _runtimeSchema;
		
#if UNITY_EDITOR
		public IReadOnlyDictionary<int, string> NodeNameMap => _nodeNameMap;
		public IReadOnlyDictionary<int, string> PropertyNameMap => _propertyNameMap;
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
			
#if UNITY_6000_0_OR_NEWER
			var entityId = GetEntityId();
#else
			var entityId = GetInstanceID();
#endif
			
#if UNITY_EDITOR
			using var entityNodeMap = new NativeHashMap<EntityId, int>(4, Allocator.Temp);
			
			_runtimeSchema = JsonSchemaNodeCompiler.Compile(root, entityId, allocator, entityNodeMap);
			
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