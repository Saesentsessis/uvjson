using Saesentsessis.Json.Schema.Runtime;
using Saesentsessis.Json.Schema.Validation.Core;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;

namespace Saesentsessis.Json.Schema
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

			if (length < TwoStageMinimumLength)
				new StructuralValidator<Utf8CodeUnits>(data, length, AllowsEmpty(options), context.MaxDepth, output).Run();
			else
				new TwoStageStructuralValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(data, length,
					AllowsEmpty(options), context.MaxDepth, context.Stack, output).Run();
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static void ValidateUtf16(ushort* data, int length, JsonValidationOptions options,
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (length < TwoStageMinimumLength)
				new StructuralValidator<Utf16CodeUnits>((byte*)data, length, AllowsEmpty(options), context.MaxDepth,
					output).Run();
			else
				new TwoStageStructuralValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>((byte*)data,
					length, AllowsEmpty(options), context.MaxDepth, context.Stack, output).Run();
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static void ValidateSchemaUtf8(byte* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, schema, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (length < TwoStageMinimumLength)
				new SchemaValidator<Utf8CodeUnits>(data, length, schema, AllowsEmpty(options), context.MaxDepth,
					context.Scratch, context.ScratchWords, output).Run();
			else
				new TwoStageSchemaValidator<Utf8CodeUnits, JsonStructuralIndexSource<Utf8CodeUnits>>(data, length, schema,
					AllowsEmpty(options), context.MaxDepth, context.Stack, context.Scratch, context.ScratchWords, output).Run();
		}

		[BurstCompile(DisableSafetyChecks = true)]
		public static void ValidateSchemaUtf16(ushort* data, int length, in JsonSchemaView schema,
			JsonValidationOptions options, ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, schema, ref context, out result) == false)
				return;

			var output = (JsonOperationResult*)UnsafeUtility.AddressOf(ref result);

			if (length < TwoStageMinimumLength)
				new SchemaValidator<Utf16CodeUnits>((byte*)data, length, schema, AllowsEmpty(options), context.MaxDepth,
					context.Scratch, context.ScratchWords, output).Run();
			else
				new TwoStageSchemaValidator<Utf16CodeUnits, JsonStructuralIndexSource<Utf16CodeUnits>>((byte*)data,
					length, schema, AllowsEmpty(options), context.MaxDepth, context.Stack, context.Scratch,
					context.ScratchWords, output).Run();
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
			ref JsonValidationContext context, out JsonOperationResult result)
		{
			if (CheckArguments(data, length, ref context, out result) == false)
				return false;

			if (schema.IsCreated)
				return true;

			JsonOperationResult.InvalidSchemaView(out result);
			return false;
		}
	}
}
