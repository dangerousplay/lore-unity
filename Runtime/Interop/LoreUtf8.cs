#nullable enable
using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Lore.Unity.Interop
{
    /// <summary>
    /// UTF-8 marshaling helpers compatible with Unity 2022.3 (.NET Standard 2.1 / .NET Framework 4.x).
    /// </summary>
    public static class LoreUtf8
    {
        public static IntPtr AllocUtf8(string? value)
        {
            if (value == null)
            {
                return IntPtr.Zero;
            }

            var bytes = Encoding.UTF8.GetBytes(value);
            var ptr = Marshal.AllocHGlobal(bytes.Length + 1);
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            Marshal.WriteByte(ptr, bytes.Length, 0);
            return ptr;
        }

        public static void FreeUtf8(IntPtr ptr)
        {
            if (ptr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(ptr);
            }
        }

        public static string? PtrToStringUtf8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero)
            {
                return null;
            }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
            return Marshal.PtrToStringUTF8(ptr);
#else
            var length = 0;
            while (Marshal.ReadByte(ptr, length) != 0)
            {
                length++;
            }

            if (length == 0)
            {
                return string.Empty;
            }

            var buffer = new byte[length];
            Marshal.Copy(ptr, buffer, 0, length);
            return Encoding.UTF8.GetString(buffer);
#endif
        }
    }
}
