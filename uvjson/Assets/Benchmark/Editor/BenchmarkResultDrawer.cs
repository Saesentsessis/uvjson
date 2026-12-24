using Saesentsessis.Json.Schema.Utils;
using Saesentsessis.Tests.Json.Schema;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Saesentsessis.Editor.Json.Schema.Tests
{
	[CustomPropertyDrawer(typeof(ValidationRulesBenchmark.BenchmarkResult))]
	public class BenchmarkResultDrawer : PropertyDrawer
	{
		private const float WidthOffset = 52f;
		private const float HeightOffset = 16f;
		private const float GraphSlotWidth = 4f;
		private const int GraphHeight = 36 * 5;
		
		private static readonly float FieldHeight = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;

		private static readonly Color[] GraphColors = 
		{
			new(0.7f, 0.9f, 0.3f),
			new(0.6f, 0.8f, 0.25f),
		};
		
		public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
		{
			if (property.isExpanded == false)
				return FieldHeight;
			
			return FieldHeight * 2 + GraphHeight - EditorGUIUtility.standardVerticalSpacing;
		}

		public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
		{
			var labelWidth = EditorGUIUtility.labelWidth - 48f;
			var rect = new Rect(position.x, position.y, labelWidth, EditorGUIUtility.singleLineHeight);

			EditorGUI.BeginProperty(position, label, property);

			property.isExpanded = EditorGUI.Foldout(rect, property.isExpanded, label, true);
			
			var self = (ValidationRulesBenchmark.BenchmarkResult)property.boxedValue;

			var min = TimingUtils.TicksToMicroseconds(self.minTime);
			var max = TimingUtils.TicksToMicroseconds(self.maxTime);

			var infoRect = new Rect(position.x + labelWidth, position.y, (position.width - labelWidth) / 5f,
				EditorGUIUtility.singleLineHeight);

			EditorGUI.LabelField(infoRect, $"SUM {FormatUtils.FormatTicks(self.totalTime)}", EditorStyles.miniLabel);
			
			infoRect.x += infoRect.width;
			EditorGUI.LabelField(infoRect, $"AVG {FormatUtils.FormatTicks(self.averageTime)}", EditorStyles.miniLabel);

			infoRect.x += infoRect.width;
			EditorGUI.LabelField(infoRect, $"MED {FormatUtils.FormatTicks(self.medianTime)}", EditorStyles.miniLabel);

			infoRect.x += infoRect.width;
			EditorGUI.LabelField(infoRect, $"MIN {FormatUtils.FormatTicks(self.minTime)}", EditorStyles.miniLabel);
			
			infoRect.x += infoRect.width;
			EditorGUI.LabelField(infoRect, $"MAX {FormatUtils.FormatTicks(self.maxTime)}", EditorStyles.miniLabel);

			if (property.isExpanded == false)
			{
				EditorGUI.EndProperty();
				return;
			}

			var graphRect = new Rect(position.x + WidthOffset, position.y + FieldHeight - EditorGUIUtility.standardVerticalSpacing,
				position.width - WidthOffset, position.height - FieldHeight - HeightOffset);
			
			var timeRect = new Rect(position.x, graphRect.y, WidthOffset, graphRect.height);
			var sampleRect = new Rect(graphRect.x, graphRect.y + graphRect.height, graphRect.width, HeightOffset);

			if (Event.current.type == EventType.Repaint)
			{
				EditorGUI.DrawRect(graphRect, new Color(0, 0, 0, 0.25f));
				
				var samples = self.samples;
				DrawTimesBar(timeRect, graphRect, min, max);
				DrawSamplesBar(sampleRect, samples.Length);
				DrawGraph(graphRect, min, max, samples);
			}

			EditorGUI.EndProperty();
		}

		private static void DrawTimesBar(Rect barRect, Rect graphRect, double min, double max)
		{
			Rect entryRect;
			
			if (min.Equals(max))
			{
				entryRect = new Rect(barRect.x, barRect.y + (barRect.height - EditorGUIUtility.singleLineHeight) * 0.5f, barRect.width,
					EditorGUIUtility.singleLineHeight);
				
				EditorGUI.LabelField(entryRect, TimingUtils.FormatMicroseconds(min), EditorStyles.miniLabel);
				
				return;
			}

			var spacing = EditorGUIUtility.standardVerticalSpacing;
			var halfLineHeight = EditorGUIUtility.singleLineHeight * 0.5f;
			var lineRect = new Rect(graphRect.x, graphRect.y, graphRect.width, 1f);
			entryRect = new Rect(barRect.x, barRect.y - spacing, barRect.width,
				EditorGUIUtility.singleLineHeight);

			var stepCount = (int)math.max(2, math.round(barRect.height / (entryRect.height * 2f)));
			var stepHeight = barRect.height / stepCount;

			EditorGUI.LabelField(entryRect, TimingUtils.FormatMicroseconds(max), EditorStyles.miniLabel);
			
			entryRect.y += stepHeight * 0.5f + halfLineHeight + spacing;
			
			for (var i = 1; i < stepCount; i++)
			{
				var t = (double)i / stepCount;
				var value = math.lerp(max, min, t);
				
				EditorGUI.LabelField(entryRect, TimingUtils.FormatMicroseconds(value), EditorStyles.miniLabel);

				lineRect.y = entryRect.y + halfLineHeight;
				EditorGUI.DrawRect(lineRect, new Color(1f, 1f, 1f, 0.15f)); 
				
				entryRect.y += stepHeight;
			}
			
			entryRect.y = barRect.y + barRect.height - entryRect.height + spacing;
			
			EditorGUI.LabelField(entryRect, TimingUtils.FormatMicroseconds(min), EditorStyles.miniLabel);
		}

		private static void DrawSamplesBar(Rect rect, int count)
		{
			var entryRect = new Rect(rect.x, rect.y, 10f, rect.height);
			
			EditorGUI.LabelField(entryRect, "0", EditorStyles.miniLabel);

			var countContent = new GUIContent((count - 1).ToString());

			entryRect.width = EditorStyles.miniLabel.CalcSize(countContent).x;
			entryRect.x += rect.width - entryRect.width;
			
			EditorGUI.LabelField(entryRect, countContent, EditorStyles.miniLabel);
		}

		private static void DrawGraph(Rect rect, double min, double max, long[] samples)
		{
			if (samples.Length == 1)
			{
				rect.y += rect.height * 0.5f;
				rect.height *= 0.5f;
				EditorGUI.DrawRect(rect, GraphColors[0]);
			}
			
			var sampleWidth = rect.width / samples.Length;

			var maxValue = 0L;
			var lastX = rect.x;
			var currentX = rect.x;

			float width;
			float height;
			double value;

			var stripeIndex = 0;
			var length = samples.Length;
			for (var i = 0; i < length; i++)
			{
				var sample = samples[i];
				maxValue = math.max(maxValue, sample);
				currentX += sampleWidth;

				width = currentX - math.floor(lastX) - 1;
				
				if (width <= GraphSlotWidth)
					continue;
				
				value = TimingUtils.TicksToMicroseconds(maxValue);
				height = math.ceil((float)math.min(math.unlerp(min, max, value), 1.0) * rect.height);
				
				if (height >= 1f)
					EditorGUI.DrawRect(
						new Rect(
							math.floor(lastX),
							math.floor(rect.y + rect.height - height),
							math.floor(width),
							height
						),
						GraphColors[stripeIndex % GraphColors.Length]
					);
				
				lastX = currentX;
				maxValue = 0L;
				stripeIndex++;
			}

			width = rect.x + rect.width - lastX;
			value = TimingUtils.TicksToMicroseconds(maxValue);
			height = (float)math.min(math.unlerp(min, max, value), 1.0) * rect.height;

			if (height < 1f)
				return;
			
			EditorGUI.DrawRect(
				new Rect(
					math.floor(lastX),
					math.floor(rect.y + rect.height - height),
					math.floor(width),
					height
				),
				GraphColors[0]
			);
		}
	}
}