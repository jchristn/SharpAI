namespace SharpAI.Classes.Runtime
{
    using System;
    using System.Runtime.InteropServices;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void MtmdLogSetter(IntPtr callback, IntPtr userData);
}
