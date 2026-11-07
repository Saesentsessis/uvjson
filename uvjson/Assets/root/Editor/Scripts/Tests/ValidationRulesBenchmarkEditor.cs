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

			var rawA = TimingUtils.TicksToMicroseconds(stats.rawTimeA);
			var rawB = TimingUtils.TicksToMicroseconds(stats.rawTimeB);
			var effectiveA = TimingUtils.TicksToMicroseconds(stats.effectiveTimeA);
			var effectiveB = TimingUtils.TicksToMicroseconds(stats.effectiveTimeB);
			
			EditorGUI.LabelField(rect, $"WARM {TimingUtils.FormatMicroseconds(TimingUtils.TicksToMicroseconds(stats.warmupTime))}", EditorStyles.miniBoldLabel);

			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"RAWA {TimingUtils.FormatMicroseconds(rawA)}", EditorStyles.miniBoldLabel);

			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"EFFA {TimingUtils.FormatMicroseconds(effectiveA)} ({TimingUtils.FormatPercent(effectiveA / rawA)})", EditorStyles.miniBoldLabel);
			
			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"RAWB {TimingUtils.FormatMicroseconds(rawB)}", EditorStyles.miniBoldLabel);
			
			rect.x += rect.width;
			EditorGUI.LabelField(rect, $"EFFB {TimingUtils.FormatMicroseconds(effectiveB)} ({TimingUtils.FormatPercent(effectiveB / rawB)})", EditorStyles.miniBoldLabel);
			
			var resultsBProp = serializedObject.FindProperty("resultsB");
			
			serializedObject.Update();
			EditorGUILayout.PropertyField(resultsAProp);
			EditorGUILayout.PropertyField(resultsBProp);
			serializedObject.ApplyModifiedProperties();
		}
	}
}
