using System.Text;
using System.Runtime.InteropServices;

namespace PasteType;

internal static class KeyboardInput
{
    private const uint InputKeyboard = 1;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint Unicode = 0x0004;

    internal static bool EscapePressed => IsPressed(0x1B);
    internal static bool ModifierPressed =>
        IsPressed(0x10) || IsPressed(0x11) || IsPressed(0x12) || IsPressed(0x5B) || IsPressed(0x5C);

    internal static nint ForegroundWindow => GetForegroundWindow();

    internal static nint GetFocusedControl(nint window)
    {
        uint thread = GetWindowThreadProcessId(window, out _);
        if (thread == 0)
            return 0;

        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
    }

    internal static bool SendCharacter(Rune character)
    {
        if (character.Value is '\n' or '\t')
        {
            ushort key = character.Value == '\n' ? (ushort)0x0D : (ushort)0x09;
            return Send([Key(key, 0, 0), Key(key, 0, KeyUp)]);
        }

        Span<char> units = stackalloc char[2];
        int count = character.EncodeToUtf16(units);
        var events = new Input[count * 2];
        for (int i = 0; i < count; i++)
        {
            events[i * 2] = Key(0, units[i], Unicode);
            events[i * 2 + 1] = Key(0, units[i], Unicode | KeyUp);
        }
        return Send(events);
    }

    internal static bool ClearAutoIndent()
    {
        const ushort shift = 0x10;
        const ushort home = 0x24;
        const ushort backspace = 0x08;
        // The marker ensures there is a selection even on an unindented line.
        // A smart Home key first goes to the marker and then to column one.
        return Send([
            Key(0, 'x', Unicode), Key(0, 'x', Unicode | KeyUp),
            Key(shift, 0, 0),
            Key(home, 0, ExtendedKey), Key(home, 0, ExtendedKey | KeyUp),
            Key(home, 0, ExtendedKey), Key(home, 0, ExtendedKey | KeyUp),
            Key(shift, 0, KeyUp),
            Key(backspace, 0, 0), Key(backspace, 0, KeyUp)
        ]);
    }

    private static bool Send(Input[] events) =>
        SendInput((uint)events.Length, events, Marshal.SizeOf<Input>()) == events.Length;

    private static Input Key(ushort virtualKey, ushort scanCode, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputData
        {
            Keyboard = new KeyInput { VirtualKey = virtualKey, ScanCode = scanCode, Flags = flags }
        }
    };

    private static bool IsPressed(int virtualKey) => GetAsyncKeyState(virtualKey) < 0;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    // INPUT is a union. The mouse member determines its size on x64.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size;
        public uint Flags;
        public nint Active;
        public nint Focus;
        public nint Capture;
        public nint MenuOwner;
        public nint MoveSize;
        public nint Caret;
        public int CaretLeft;
        public int CaretTop;
        public int CaretRight;
        public int CaretBottom;
    }
}
