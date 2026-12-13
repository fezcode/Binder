using System.Runtime.InteropServices;

namespace Binder.Core.Operations;

/// <summary>
/// Plain sentences for the shell's copy-engine errors. These share their numeric facility with unrelated
/// Windows components, so the generic HRESULT lookup gives nonsense ("The NapAgent service is not running").
/// </summary>
public static class ShellErrors
{
    /// <summary>Another program holds the item open (the copy engine's codes and Windows' sharing/lock violations).</summary>
    public static bool IsInUse(int hr) => (uint)hr is 0x80270027 or 0x80270028 or 0x80070020 or 0x80070021;

    public static string Describe(int hr) => (uint)hr switch
    {
        0x80270027 or 0x80270028 or 0x80070020 or 0x80070021 => "It's in use by another program.",
        0x80270021 or 0x80270022 => "Access is denied.",
        0x80270023 or 0x80270024 => "The path is too long.",
        0x80270025 or 0x80270026 => "The network connection was lost.",
        0x8027000B or 0x8027000C => "A file and a folder with the same name can't replace each other.",
        0x8027000D => "The file is too large for the destination drive.",
        0x8027000E => "The destination drive is full.",
        0x80270003 => "The source and the destination are the same file.",
        0x80270002 => "Administrator permission is required.",
        _ when ((uint)hr & 0xFFFF0000) == 0x80270000 => "Windows couldn't complete this item.",
        _ => Marshal.GetExceptionForHR(hr)?.Message ?? "Windows couldn't complete this item.",
    };
}
