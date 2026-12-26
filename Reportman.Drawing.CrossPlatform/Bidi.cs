using System;
using System.Runtime.InteropServices;

namespace Reportman.Drawing
{
    /// <summary>
    /// The bidirectional analysis this engine needs from ICU: paragraph levels, logical
    /// levels per character and visual runs. Two implementations behind it: icu.net (Windows,
    /// Linux — the versioned libicuuc/libicui18n) and, on Android and macOS, the platform's own
    /// ICU4C: <c>libicu.so</c>, the stable C API Android exports to apps since API 31
    /// (public.libraries.txt), and <c>/usr/lib/libicucore.dylib</c> of macOS, with the same
    /// unversioned symbols. icu.net cannot run on Android at all (its platform detection
    /// throws on "Android (API level N)") nor on a Mac without a versioned ICU installed
    /// ("Can't load ICU library"), and shipping ICU would add ~30 MB for a library the system
    /// already has. On Windows icu.net needs the libraries of a package (Icu4c.Win.Min) next to the
    /// program; without them, the ICU of Windows itself (<c>icu.dll</c>, since Windows 10 1903 and
    /// Windows Server 2022) is used.
    /// </summary>
    internal interface IBidiPara : IDisposable
    {
        /// <summary>Analyzes a paragraph. 255 as level = default direction from the text.</summary>
        void SetPara(string text, byte paraLevel);
        /// <summary>The resolved embedding level of the character at <paramref name="charIndex"/>.</summary>
        byte GetLevelAt(int charIndex);
        /// <summary>Number of visual runs of the paragraph.</summary>
        int CountRuns();
        /// <summary>The <paramref name="runIndex"/>-th visual run; returns true when it is right-to-left.</summary>
        bool GetVisualRun(int runIndex, out int logicalStart, out int length);
        /// <summary>The paragraph level (odd = RTL paragraph).</summary>
        byte GetParaLevel();
    }

    /// <summary>Picks the BiDi implementation for this platform.</summary>
    internal static class BidiFactory
    {
        public static IBidiPara Create()
        {
#if !NETFRAMEWORK
            if (icuNetMissing || IcuNative.Available)
                return new BidiNative();
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    return new BidiIcuNet();
                }
                catch (Exception) when (IcuNative.UseWindowsIcu())
                {
                    // A program without the package of icu.net's libraries: from now on, the ICU of Windows
                    icuNetMissing = true;
                    return new BidiNative();
                }
            }
#endif
            return new BidiIcuNet();
        }
#if !NETFRAMEWORK
        private static volatile bool icuNetMissing;
#endif
    }

    /// <summary>BiDi through icu.net.</summary>
    internal sealed class BidiIcuNet : IBidiPara
    {
        private readonly Icu.BiDi bidi;
        private static bool initialized;

        public BidiIcuNet()
        {
            if (!initialized)
            {
                Icu.Wrapper.Init();
                initialized = true;
            }
            bidi = new Icu.BiDi();
        }
        public void SetPara(string text, byte paraLevel) { bidi.SetPara(text, paraLevel, null); }
        public byte GetLevelAt(int charIndex) { return bidi.GetLevelAt(charIndex); }
        public int CountRuns() { return bidi.CountRuns(); }
        public bool GetVisualRun(int runIndex, out int logicalStart, out int length)
        {
            var dir = bidi.GetVisualRun(runIndex, out logicalStart, out length);
            return dir.ToString().Contains("RTL");
        }
        public byte GetParaLevel() { return bidi.GetParaLevel(); }
        public void Dispose() { bidi.Dispose(); }
    }

#if !NETFRAMEWORK
    /// <summary>
    /// The handful of ICU4C entry points the engine uses, bound by function pointer to the
    /// library of the system with unversioned symbols: <c>libicu.so</c> on Android,
    /// <c>/usr/lib/libicucore.dylib</c> on macOS. Only probed there; elsewhere
    /// <see cref="Available"/> is false and icu.net is used. On Windows, <see cref="UseWindowsIcu"/>
    /// binds them to <c>icu.dll</c> of the system, for a program where icu.net finds no library.
    /// </summary>
    internal static unsafe class IcuNative
    {
        private static bool probed;
        private static bool available;
        private static readonly object gate = new object();

        internal static delegate* unmanaged<IntPtr> ubidi_open;
        internal static delegate* unmanaged<IntPtr, void> ubidi_close;
        internal static delegate* unmanaged<IntPtr, ushort*, int, byte, byte*, int*, void> ubidi_setPara;
        internal static delegate* unmanaged<IntPtr, int, byte> ubidi_getLevelAt;
        internal static delegate* unmanaged<IntPtr, int*, int> ubidi_countRuns;
        internal static delegate* unmanaged<IntPtr, int, int*, int*, int> ubidi_getVisualRun;
        internal static delegate* unmanaged<IntPtr, byte> ubidi_getParaLevel;

        /// <summary>The ICU major version the platform reports (0 when unknown).</summary>
        public static int Version { get; private set; }

        public static bool Available
        {
            get
            {
                if (probed)
                    return available;
                lock (gate)
                {
                    if (probed)
                        return available;
                    probed = true;
                    available = Probe();
                    return available;
                }
            }
        }

        private static readonly Lazy<bool> windowsIcu = new Lazy<bool>(() => OperatingSystem.IsWindows()
            && Bind(System.IO.Path.Combine(Environment.SystemDirectory, "icu.dll")));

        /// <summary>Binds the entry points to the ICU of Windows; false on a Windows without it.</summary>
        public static bool UseWindowsIcu() { return windowsIcu.Value; }

        private static bool Probe()
        {
            if (OperatingSystem.IsAndroid())
                return Bind("libicu.so");
            if (OperatingSystem.IsMacOS())
                return Bind("/usr/lib/libicucore.dylib");
            return false;
        }

        private static bool Bind(string library)
        {
            try
            {
                if (!NativeLibrary.TryLoad(library, out IntPtr lib) || lib == IntPtr.Zero)
                    return false;
                IntPtr p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_open", out p)) return false;
                ubidi_open = (delegate* unmanaged<IntPtr>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_close", out p)) return false;
                ubidi_close = (delegate* unmanaged<IntPtr, void>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_setPara", out p)) return false;
                ubidi_setPara = (delegate* unmanaged<IntPtr, ushort*, int, byte, byte*, int*, void>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_getLevelAt", out p)) return false;
                ubidi_getLevelAt = (delegate* unmanaged<IntPtr, int, byte>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_countRuns", out p)) return false;
                ubidi_countRuns = (delegate* unmanaged<IntPtr, int*, int>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_getVisualRun", out p)) return false;
                ubidi_getVisualRun = (delegate* unmanaged<IntPtr, int, int*, int*, int>)p;
                if (!NativeLibrary.TryGetExport(lib, "ubidi_getParaLevel", out p)) return false;
                ubidi_getParaLevel = (delegate* unmanaged<IntPtr, byte>)p;
                if (NativeLibrary.TryGetExport(lib, "u_getVersion", out p) && p != IntPtr.Zero)
                {
                    byte* v = stackalloc byte[4];
                    ((delegate* unmanaged<byte*, void>)p)(v);
                    Version = v[0];
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>BiDi on the platform ICU (Android, macOS, Windows). The text is pinned for as long as ICU may look at it.</summary>
    internal sealed unsafe class BidiNative : IBidiPara
    {
        private IntPtr handle;
        private GCHandle pin;

        public BidiNative()
        {
            handle = IcuNative.ubidi_open();
            if (handle == IntPtr.Zero)
                throw new InvalidOperationException("ubidi_open failed");
        }

        public void SetPara(string text, byte paraLevel)
        {
            Unpin();
            // ubidi_setPara keeps a pointer to the text: it must stay put until the next paragraph.
            pin = GCHandle.Alloc(text, GCHandleType.Pinned);
            int err = 0;
            IcuNative.ubidi_setPara(handle, (ushort*)pin.AddrOfPinnedObject(), text.Length, paraLevel, null, &err);
            if (err > 0)
                throw new InvalidOperationException("ubidi_setPara failed, UErrorCode " + err);
        }

        public byte GetLevelAt(int charIndex) { return IcuNative.ubidi_getLevelAt(handle, charIndex); }

        public int CountRuns()
        {
            int err = 0;
            int n = IcuNative.ubidi_countRuns(handle, &err);
            if (err > 0)
                throw new InvalidOperationException("ubidi_countRuns failed, UErrorCode " + err);
            return n;
        }

        public bool GetVisualRun(int runIndex, out int logicalStart, out int length)
        {
            int start, len;
            int dir = IcuNative.ubidi_getVisualRun(handle, runIndex, &start, &len);   // UBIDI_LTR = 0, UBIDI_RTL = 1
            logicalStart = start;
            length = len;
            return dir == 1;
        }

        public byte GetParaLevel() { return IcuNative.ubidi_getParaLevel(handle); }

        private void Unpin()
        {
            if (pin.IsAllocated)
                pin.Free();
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                IcuNative.ubidi_close(handle);
                handle = IntPtr.Zero;
            }
            Unpin();
        }
    }
#endif
}
