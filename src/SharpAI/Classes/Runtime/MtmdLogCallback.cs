namespace SharpAI.Classes.Runtime
{
    using System;
    using System.Runtime.InteropServices;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void MtmdLogCallback(int level, IntPtr text, IntPtr userData);
}
