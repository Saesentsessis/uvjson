using System.Runtime.CompilerServices;
using Saesentsessis.Json.Schema.Results;
using Saesentsessis.Json.Schema.Validation.Core;
using Saesentsessis.Json.Schema.Validation.Core.Characters;
using Saesentsessis.Json.Schema.Validation.Core.Structure;
using Saesentsessis.Json.Schema.Validation.Core.Validators;
using Unity.Burst;
using Unity.Burst.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema.Validation
{
	/// <summary>
	/// Burst-compiled JSON validation entry points, callable directly from managed code and from Burst code (jobs).
	/// </summary>
	/// <remarks>
	/// <para>Every call writes <c>result</c>: <see cref="JsonOperationError.None"/> means valid.
	/// <see cref="JsonOperationResult.IsResourceError"/> separates usage and limit failures (invalid arguments,
	/// uncreated context or schema view, depth limit) from invalid input.</para>
	/// <para><c>data</c> must be readable for <c>length</c> code units (bytes for UTF-8, chars for UTF-16); no padding
	/// is required. <see cref="JsonOperationResult.CharacterIndex"/> is in the same units.</para>
	/// <para>The overloads taking spans or a <see cref="Unity.Collections.NativeReference{T}"/> context are thin
	/// managed forwarders (JsonValidator.Overloads.cs).</para>
	/// <para>Inputs shorter than <see cref="TwoStageMinimumLength"/> code units run the single-pass validators, which
	/// have no setup cost; longer ones run the two-stage (SIMD) validators. Both give identical results.</para>
	/// </remarks>
	[BurstCompile]
	public static unsafe partial class JsonValidator
	{
		/// <summary>
		/// The length (in code units) from which the two-stage validators run. Measured on an i5-11400F (AVX2): they
		/// carry about 40-60 ns of setup per document and overtake the single-pass ones at about 100 units on ASCII
		/// records and 60-100 on non-ASCII text, later for schema validation of records; arrays of short numbers favour
		/// the single-pass ones at every size.
		/// </summary>
		internal const int TwoStageMinimumLength = 128;

		[BurstCompile(DisableSafetyChecks = true)]
		public static void ValidateUtf8(byte* data, int length, JsonValidationOptions options,
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (Hint.Unlikely((options & JsonValidationOptions.RejectDuplicateKeys) != 0))
				ValidateDistinctKeys<Utf8CodeUnits>(data, length, options, ref context, output);
			else if (length < TwoStageMinimumLength)
				new StructuralValidator<Utf8CodeUnits>(data, length, AllowsEmpty(options), context.MaxDepth, output).Run();
			else
				new TwoStageStructuralValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(data, length,
					AllowsEmpty(options), context.MaxDepth, context.Stack, output).Run();

			if (Hint.Unlikely(result.ErrorCode != JsonOperationError.None))
				OnFailure<Utf8CodeUnits>(data, length, ref context, output);
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static void ValidateUtf16(ushort* data, int length, JsonValidationOptions options,
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (Hint.Unlikely((options & JsonValidationOptions.RejectDuplicateKeys) != 0))
				ValidateDistinctKeys<Utf16CodeUnits>((byte*)data, length, options, ref context, output);
			else if (length < TwoStageMinimumLength)
				new StructuralValidator<Utf16CodeUnits>((byte*)data, length, AllowsEmpty(options), context.MaxDepth,
					output).Run();
			else
				new TwoStageStructuralValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>((byte*)data,
					length, AllowsEmpty(options), context.MaxDepth, context.Stack, output).Run();

			if (Hint.Unlikely(result.ErrorCode != JsonOperationError.None))
				OnFailure<Utf16CodeUnits>((byte*)data, length, ref context, output);
		}

		// Without DisableSafetyChecks, which would drop the check of the view
		[BurstCompile]
		public static void ValidateSchemaUtf8(byte* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			schema.CheckRead();

			if (CheckArguments(data, length, schema, options, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (length < TwoStageMinimumLength)
				new SchemaValidator<Utf8CodeUnits>(data, length, schema, options, context.MaxDepth,
					context.Scratch, context.ScratchWords, context.SeenSet, output).Run();
			else
				new TwoStageSchemaValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(data, length, schema,
					options, context.MaxDepth, context.Stack, context.Scratch, context.ScratchWords, context.SeenSet, output).Run();

			if (Hint.Unlikely(result.ErrorCode != JsonOperationError.None))
				OnFailure<Utf8CodeUnits>(data, length, ref context, output);
		}

		[BurstCompile]
		public static void ValidateSchemaUtf16(ushort* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			schema.CheckRead();

			if (CheckArguments(data, length, schema, options, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (length < TwoStageMinimumLength)
				new SchemaValidator<Utf16CodeUnits>((byte*)data, length, schema, options, context.MaxDepth,
					context.Scratch, context.ScratchWords, context.SeenSet, output).Run();
			else
				new TwoStageSchemaValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>((byte*)data,
					length, schema, options, context.MaxDepth, context.Stack, context.Scratch,
					context.ScratchWords, context.SeenSet, output).Run();

			if (Hint.Unlikely(result.ErrorCode != JsonOperationError.None))
				OnFailure<Utf16CodeUnits>((byte*)data, length, ref context, output);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void OnFailure<TUnits>(byte* data, int length, ref JsonValidationContext context, JsonOperationResult* output)
			where TUnits : unmanaged, ICodeUnits
		{
			JsonErrorToken<TUnits>.Locate(data, length, output);

			// The objects and arrays that were open are still in it
			context.SeenSet->Clear();
		}

		/// <summary>
		/// Structural validation that fails on duplicate keys: schema validation of a value that nothing is known about, which
		/// looks for them anyway.
		/// </summary>
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static void ValidateDistinctKeys<TUnits>(byte* data, int length, JsonValidationOptions options,
			ref JsonValidationContext context, JsonOperationResult* output) where TUnits : unmanaged, ICodeUnits
		{
			// Without nodes, its root index is -1
			var schema = new JsonSchemaView(null, 0, null, 0, null, 0);

			if (length < TwoStageMinimumLength)
				new SchemaValidator<TUnits>(data, length, schema, options, context.MaxDepth, context.Scratch,
					context.ScratchWords, context.SeenSet, output).Run();
			else
				new TwoStageSchemaValidator<TUnits, JsonStructuralIndexSource<TUnits>>(data, length, schema, options,
					context.MaxDepth, context.Stack, context.Scratch, context.ScratchWords, context.SeenSet, output).Run();
		}

		private static bool AllowsEmpty(JsonValidationOptions options)
		{
			return (options & JsonValidationOptions.AllowEmpty) != 0;
		}

		/// <summary>On success leaves <paramref name="result"/> as <see cref="JsonOperationResult.Succeeded"/>,
		/// which the validators rely on: they only write failures.</summary>
		private static bool CheckArguments(void* data, int length, ref JsonValidationContext context,
			out JsonOperationResult result)
		{
			if (length < 0 || (data == null && length > 0))
			{
				JsonOperationResult.InvalidArguments(out result);
				return false;
			}

			if (context.IsCreated == false)
			{
				JsonOperationResult.InvalidContext(out result);
				return false;
			}

			result = JsonOperationResult.Succeeded;
			return true;
		}

		private static bool CheckArguments(void* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, ref context, out result) == false)
				return false;

			if (JsonStringLength<Utf8CodeUnits>.AreOptionsValid(options) == false)
			{
				JsonOperationResult.InvalidArguments(out result);
				return false;
			}

			if (schema.IsCreated)
				return true;

			JsonOperationResult.InvalidSchemaView(out result);
			return false;
		}
	}
}
