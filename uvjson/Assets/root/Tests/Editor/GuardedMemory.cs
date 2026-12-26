using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using UnityEngine;

namespace Saesentsessis.Tests.Editor.Json.Schema
{
	/// <summary>
	/// Memory with a no-access page on each side, so a read just before or just past an input placed against either
	/// end crashes instead of passing unnoticed. Windows and Linux: <see cref="RequireSupport"/> ignores the test elsewhere.
	/// </summary>
	/// <remarks>A crash takes the Editor down: the test run then stops without results, and the log shows where.</remarks>
	public sealed unsafe class GuardedMemory : IDisposable
	{
		private const uint MemCommitReserve = 0x3000;
		private const uint MemRelease = 0x8000;
		private const uint PageReadWrite = 0x04;
		private const uint PageNoAccess = 0x01;

		// Linux
		private const int ProtNone = 0;
		private const int ProtReadWrite = 0x3;
		private const int MapPrivateAnonymous = 0x22;

		private readonly byte* _base;
		private readonly byte* _data;
		private readonly long _dataBytes;
		private readonly long _totalBytes;

		/// <param name="capacityBytes">The largest input to place.</param>
		public GuardedMemory(int capacityBytes)
		{
			RequireSupport();

			long pageSize = Environment.SystemPageSize;
			var dataPages = Math.Max(1, (capacityBytes + pageSize - 1) / pageSize);

			_dataBytes = dataPages * pageSize;
			_totalBytes = _dataBytes + 2 * pageSize;
			_base = Allocate(_totalBytes);

			Assert.IsTrue(_base != null, "Allocating the pages failed.");

			_data = _base + pageSize;

			Assert.IsTrue(ForbidAccess(_base, pageSize), "Protecting the front guard page failed.");
			Assert.IsTrue(ForbidAccess(_data + _dataBytes, pageSize), "Protecting the back guard page failed.");
		}

		/// <summary>The largest input that fits.</summary>
		public long Capacity => _dataBytes;

		private static bool IsWindows => Application.platform == RuntimePlatform.WindowsEditor;
		private static bool IsLinux => Application.platform == RuntimePlatform.LinuxEditor;

		public static void RequireSupport()
		{
			if (IsWindows == false && IsLinux == false)
				Assert.Ignore("Guard pages are implemented for the Windows and Linux Editors only.");
		}

		/// <summary>Copies <paramref name="bytes"/> so they end at the back guard page.</summary>
		public byte* PlaceAtEnd(ReadOnlySpan<byte> bytes) => Place(bytes, _data + _dataBytes - bytes.Length);

		/// <summary>Copies <paramref name="bytes"/> so they start at the front guard page.</summary>
		public byte* PlaceAtStart(ReadOnlySpan<byte> bytes) => Place(bytes, _data);

		/// <summary>Copies the UTF-16 units of <paramref name="text"/> so they end at the back guard page.</summary>
		public ushort* PlaceAtEnd(string text) => (ushort*)PlaceAtEnd(MemoryMarshal.AsBytes(text.AsSpan()));

		/// <summary>Copies the UTF-16 units of <paramref name="text"/> so they start at the front guard page.</summary>
		public ushort* PlaceAtStart(string text) => (ushort*)PlaceAtStart(MemoryMarshal.AsBytes(text.AsSpan()));

		public void Dispose()
		{
			if (_base == null)
				return;

			if (IsWindows)
				VirtualFree((IntPtr)_base, UIntPtr.Zero, MemRelease);
			else
				munmap((IntPtr)_base, (UIntPtr)(ulong)_totalBytes);
		}

		private static byte* Allocate(long bytes)
		{
			var size = (UIntPtr)(ulong)bytes;

			if (IsWindows)
				return (byte*)VirtualAlloc(IntPtr.Zero, size, MemCommitReserve, PageReadWrite);

			// -1 is an error
			var address = mmap(IntPtr.Zero, size, ProtReadWrite, MapPrivateAnonymous, -1, IntPtr.Zero);
			return address == new IntPtr(-1) ? null : (byte*)address;
		}

		private static bool ForbidAccess(byte* page, long bytes)
		{
			return IsWindows
				? VirtualProtect((IntPtr)page, (UIntPtr)(ulong)bytes, PageNoAccess, out _)
				: mprotect((IntPtr)page, (UIntPtr)(ulong)bytes, ProtNone) == 0;
		}

		private byte* Place(ReadOnlySpan<byte> bytes, byte* destination)
		{
			Assert.LessOrEqual(bytes.Length, _dataBytes, "Input larger than the guarded capacity.");

			bytes.CopyTo(new Span<byte>(destination, bytes.Length));
			return destination;
		}

		[DllImport("kernel32", SetLastError = true)]
		private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocationType, uint protect);

		[DllImport("kernel32", SetLastError = true)]
		private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

		[DllImport("kernel32", SetLastError = true)]
		private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint freeType);

		[DllImport("libc", SetLastError = true)]
		private static extern IntPtr mmap(IntPtr address, UIntPtr length, int protection, int flags, int file, IntPtr offset);

		[DllImport("libc", SetLastError = true)]
		private static extern int mprotect(IntPtr address, UIntPtr length, int protection);

		[DllImport("libc", SetLastError = true)]
		private static extern int munmap(IntPtr address, UIntPtr length);
	}
}
