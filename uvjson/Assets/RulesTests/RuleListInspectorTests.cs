using System;
using System.Linq;
using NUnit.Framework;
using Saesentsessis.Editor.Json.Schema.Rules;
using Saesentsessis.Json.Schema.Rules;
using Saesentsessis.Tests.Editor.Json.Schema;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Saesentsessis.Tests.Json.Schema.Rules
{
	public class RuleListInspectorTests
	{
		private RulesAsset _asset;

		/// <summary>Adds an element to the list and picks its rule, as the Inspector does.</summary>
		internal static void AddRule(Object target, string list, Type rule)
		{
			using var serializedObject = new SerializedObject(target);
			var rules = serializedObject.FindProperty(list + ".rules");
			rules.arraySize++;
			serializedObject.ApplyModifiedPropertiesWithoutUndo();

			SubclassPickerDrawer.Pick(new[] { target }, rules.GetArrayElementAtIndex(rules.arraySize - 1).propertyPath, rule);
		}

		[SetUp]
		public void CreateAsset() => _asset = ScriptableObject.CreateInstance<RulesAsset>();

		[TearDown]
		public void DestroyAsset() => Object.DestroyImmediate(_asset);

		[Test]
		public void PickedRules_AreSerialized()
		{
			AddRule(_asset, "utf8", typeof(MaxLength));
			AddRule(_asset, "utf8", typeof(HasNoByteOrderMark));
			AddRule(_asset, "utf16", typeof(MaxLength));

			var copy = Object.Instantiate(_asset);

			try
			{
				Assert.AreEqual(2, copy.Utf8.Rules.Length);
				Assert.IsInstanceOf<MaxLength>(copy.Utf8.Rules[0]);
				Assert.IsInstanceOf<HasNoByteOrderMark>(copy.Utf8.Rules[1]);
				Assert.IsInstanceOf<MaxLength>(copy.Utf16.Rules[0]);
				Assert.AreNotSame(copy.Utf8.Rules[0], copy.Utf16.Rules[0]);
			}
			finally
			{
				Object.DestroyImmediate(copy);
			}
		}

		[Test]
		public void Menu_OffersOnlyWhatFitsTheEncoding()
		{
			AddRule(_asset, "utf8", typeof(MaxLength));
			AddRule(_asset, "utf16", typeof(MaxLength));
			using var serializedObject = new SerializedObject(_asset);

			var utf8 = TypesFor(serializedObject.FindProperty("utf8.rules").GetArrayElementAtIndex(0));
			var utf16 = TypesFor(serializedObject.FindProperty("utf16.rules").GetArrayElementAtIndex(0));

			CollectionAssert.AreEquivalent(new[] { typeof(HasNoByteOrderMark), typeof(IsNotEmpty), typeof(IsValidJson), typeof(MatchesSchema), typeof(MaxLength) }, utf8);
			CollectionAssert.AreEquivalent(new[] { typeof(IsNotEmpty), typeof(IsValidJson), typeof(MatchesSchema), typeof(MaxLength) }, utf16);

			static Type[] TypesFor(SerializedProperty property) =>
				SubclassPickerDrawer.GetCandidates(SubclassPickerDrawer.FieldTypeOf(property)).Select(candidate => candidate.Type).ToArray();
		}

		[Test]
		public void Inspector_Draws()
		{
			if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
				Assert.Ignore("Windows need a graphics device.");

			AddRule(_asset, "utf8", typeof(MaxLength));
			AddRule(_asset, "utf8", typeof(IsNotEmpty));
			AddRule(_asset, "utf8", typeof(MatchesSchema));

			using (var serializedObject = new SerializedObject(_asset))
			{
				serializedObject.FindProperty("utf8").isExpanded = true;
				var rules = serializedObject.FindProperty("utf8.rules");
				rules.isExpanded = true;
				rules.arraySize++;
				rules.GetArrayElementAtIndex(3).managedReferenceValue = null;
				serializedObject.ApplyModifiedPropertiesWithoutUndo();
			}

			var editor = UnityEditor.Editor.CreateEditor(_asset);
			var window = WindowHost.Open(rect =>
			{
				GUILayout.BeginArea(rect);
				editor.OnInspectorGUI();
				GUILayout.EndArea();
			}, new Vector2(420, 330));

			try
			{
				window.Redraw();
				// An empty place: every element sees the event
				window.Click(new Vector2(200f, 320f));
			}
			finally
			{
				window.Close();
				Object.DestroyImmediate(editor);
			}
		}
	}
}
