using System.Runtime.InteropServices;

namespace GamingHub.Services;

[Flags]
public enum PadButtons : uint
{
    None = 0x0000, DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008,
    Start = 0x0010, Back = 0x0020, LeftThumb = 0x0040, RightThumb = 0x0080,
    LeftShoulder = 0x0100, RightShoulder = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000
}

public readonly record struct PadState(PadButtons Buttons, short LeftX, short LeftY, short RightX, short RightY, byte LeftTrigger, byte RightTrigger)
{
    public static PadState Empty => new(PadButtons.None, 0, 0, 0, 0, 0, 0);
    public bool IsConnected { get; init; }
}

public sealed class XInputController
{
    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_GAMEPAD
    {
        public ushort wButtons;
        public byte bLeftTrigger;
        public byte bRightTrigger;
        public short sThumbLX;
        public short sThumbLY;
        public short sThumbRX;
        public short sThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_STATE
    {
        public uint dwPacketNumber;
        public XINPUT_GAMEPAD Gamepad;
    }

    [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState", ExactSpelling = true)]
    private static extern uint XInputGetState14(uint userIndex, out XINPUT_STATE state);

    public static string FormatButtons(PadButtons buttons)
    {
        var names = new List<string>();
        foreach (PadButtons value in Enum.GetValues(typeof(PadButtons)))
        {
            if (value == PadButtons.None || !IsSingleFlag((uint)value)) continue;
            if ((buttons & value) == value) names.Add(value switch
            {
                PadButtons.DpadUp => "Steuerkreuz oben", PadButtons.DpadDown => "Steuerkreuz unten",
                PadButtons.DpadLeft => "Steuerkreuz links", PadButtons.DpadRight => "Steuerkreuz rechts",
                PadButtons.Start => "Start / +", PadButtons.Back => "Back / −",
                PadButtons.LeftThumb => "Linker Stick-Klick", PadButtons.RightThumb => "Rechter Stick-Klick",
                PadButtons.LeftShoulder => "L", PadButtons.RightShoulder => "R",
                _ => value.ToString()
            });
        }
        return names.Count == 0 ? "Noch nicht belegt" : string.Join(" + ", names);
    }

    private static bool IsSingleFlag(uint value) => (value & (value - 1)) == 0;

    public PadState ReadAny()
    {
        for (var i = 0; i < 4; i++)
        {
            var state = Read(i);
            if (state.IsConnected) return state;
        }
        return PadState.Empty;
    }

    public PadState Read(int userIndex = 0)
    {
        try
        {
            if (XInputGetState14((uint)userIndex, out var state) != 0) return PadState.Empty;
            var g = state.Gamepad;
            return new PadState((PadButtons)g.wButtons, g.sThumbLX, g.sThumbLY, g.sThumbRX, g.sThumbRY, g.bLeftTrigger, g.bRightTrigger) { IsConnected = true };
        }
        catch (DllNotFoundException) { return PadState.Empty; }
        catch (EntryPointNotFoundException) { return PadState.Empty; }
    }
}
