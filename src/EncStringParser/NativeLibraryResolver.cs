using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Bit.EncStringParser;

/// <summary>
/// Teaches the uniffi-bindgen-cs generated P/Invoke calls where to find the
/// <c>bitwarden_enc_string_parser</c> cdylib. The generated file emits
/// <c>[DllImport("bitwarden_enc_string_parser")]</c>; this resolver maps that name onto the
/// platform-specific file in <c>runtimes/&lt;rid&gt;/native/</c> next to the managed assembly.
/// </summary>
/// <remarks>
/// Runs from <see cref="ModuleInitializerAttribute"/> rather than a static constructor. The
/// generated class has its own static constructor that P/Invokes
/// <c>uniffi_bitwarden_enc_string_parser_checksum_...</c> on first access; the resolver must be
/// in place <em>before</em> that happens, so we attach it at module load.
/// </remarks>
internal static class NativeLibraryResolver
{
    private const string LibraryName = "bitwarden_enc_string_parser";

#pragma warning disable CA2255 // See <remarks> on the class for why ModuleInitializer is required.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Install()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeLibraryResolver).Assembly, Resolve);
    }

    private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (libraryName != LibraryName)
        {
            return IntPtr.Zero;
        }

        var arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            var other => throw new PlatformNotSupportedException(
                $"{LibraryName} is not shipped for {other}."),
        };

        string rid, fileName;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            rid = "win-" + arch;
            fileName = LibraryName + ".dll";
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
        {
            rid = "osx-" + arch;
            fileName = "lib" + LibraryName + ".dylib";
        }
        else
        {
            rid = "linux-" + arch;
            fileName = "lib" + LibraryName + ".so";
        }

        var path = Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native", fileName);
        return NativeLibrary.Load(path, assembly, searchPath);
    }
}
