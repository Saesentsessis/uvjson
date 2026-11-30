using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Tests.Json.Schema;
using UnityEditor;

namespace Saesentsessis.Editor.Json.Schema.Tests
{
	[CustomEditor(typeof(ValidationRulesBenchmark))]
	public class ValidationRulesBenchmarkEditor : UnityEditor.Editor
	{
		public override void OnInspectorGUI()
		{
			DrawDefaultInspector();

			EditorGUILayout.Space();
			
			var resultsAProp = serializedObject.FindProperty("resultsA");

			if (resultsAProp.arraySize == 0)
				return;
			
			var typedTarget = (ValidationRulesBenchmark)target;

			var rect = EditorGUILayout.GetControlRect();
			rect.width *= 0.2f;

			var stats = typedTarget.Stats;

			var rawA = FormatUtils.FormatTicks(stats.rawTimeA);
			var rawB = FormatUtils.FormatTicks(stats.rawTimeB);
			var effectiveA = FormatUtils.FormatTicks(stats.effectiveTimeA);
			var effectiveB = FormatUtils.FormatTicks(stats.effectiveTimeB);

			var execA = (double)stats.effectiveTimeA / stats.rawTimeA;
			var execB = (double)stats.effectiveTimeB / stats.rawTimeB;
			
			EditorGUI.LabelField(rect, $"WARM {FormatUtils.FormatTicks(stats.warmupTime)}", EditorStyles.miniBoldLabel);

			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"RAWA {rawA}", EditorStyles.miniBoldLabel);

			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"EFFA {effectiveA} ({TimingUtils.FormatPercent(execA)})", EditorStyles.miniBoldLabel);
			
			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"RAWB {rawB}", EditorStyles.miniBoldLabel);
			
			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"EFFB {effectiveB} ({TimingUtils.FormatPercent(execB)})", EditorStyles.miniBoldLabel);
			
			var resultsBProp = serializedObject.FindProperty("resultsB");
			
			serializedObject.Update();
			EditorGUILayout.PropertyField(resultsAProp);
			EditorGUILayout.PropertyField(resultsBProp);
			serializedObject.ApplyModifiedProperties();
		}
	}
}
