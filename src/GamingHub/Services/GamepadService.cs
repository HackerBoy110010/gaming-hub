using System.Diagnostics;
using System.Windows.Threading;
using Vortice.DirectInput;

namespace GamingHub.Services;

/// <summary>Reads XInput first, then falls back to DirectInput for Switch/HID controller mode.</summary>
public sealed class GamepadService : IDisposable
{
    private readonly XInputController _xinput = new();
    private readonly List<IDirectInputDevice8> _directDevices = [];
    private IDirectInput8? _directInput;
    private IntPtr _windowHandle;
    private DateTime _nextRefresh;
    private bool _needsRefresh;
    private int _selectedDevice;

    public string ActiveApi { get; private set; } = "";
    public string DirectInputError { get; private set; } = "";

    public void Initialize(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
        RefreshDirectInput();
    }

    public PadState ReadAny()
    {
        var xinputState = _xinput.ReadAny();
        if (xinputState.IsConnected)
        {
            ActiveApi = "XInput";
            return xinputState;
        }

        if (_needsRefresh || (_directDevices.Count == 0 && DateTime.Now >= _nextRefresh))
            RefreshDirectInput();

        var directState = ReadDirectInput();
        if (directState.IsConnected)
        {
            ActiveApi = "DirectInput";
            return directState;
        }
        ActiveApi = "";
        return PadState.Empty;
    }

    private void RefreshDirectInput()
    {
        _nextRefresh = DateTime.Now.AddSeconds(2);
        _needsRefresh = false;
        DisposeDevices();
        DirectInputError = "";
        try
        {
            _directInput ??= DInput.DirectInput8Create();
            foreach (var instance in _directInput.GetDevices(DeviceClass.GameControl, DeviceEnumerationFlags.AttachedOnly))
            {
                // Some Switch-mode HID pads report as a generic game-control device rather than a
                // DirectInput Gamepad/Joystick. Try the joystick format for every attached game-control device.
                try
                {
                    var device = _directInput.CreateDevice(instance.InstanceGuid);
                    device.SetCooperativeLevel(_windowHandle, CooperativeLevel.NonExclusive | CooperativeLevel.Background);
                    var format = device.SetDataFormat<RawJoystickState>();
                    if (format.Failure)
                    {
                        device.Dispose();
                        continue;
                    }
                    var acquired = device.Acquire();
                    if (acquired.Failure)
                    {
                        device.Dispose();
                        continue;
                    }
                    _directDevices.Add(device);
                }
                catch (Exception ex)
                {
                    DirectInputError = ex.Message;
                }
            }
            _selectedDevice = Math.Clamp(_selectedDevice, 0, Math.Max(0, _directDevices.Count - 1));
        }
        catch (Exception ex)
        {
            DirectInputError = ex.Message;
        }
    }

    private PadState ReadDirectInput()
    {
        for (var i = 0; i < _directDevices.Count; i++)
        {
            var device = _directDevices[(_selectedDevice + i) % _directDevices.Count];
            try
            {
                var poll = device.Poll();
                if (poll.Failure)
                {
                    var acquire = device.Acquire();
                    if (acquire.Failure)
                    {
                        _needsRefresh = true;
                        continue;
                    }
                    poll = device.Poll();
                    if (poll.Failure) continue;
                }

                var state = device.GetCurrentJoystickState();
                var buttons = MapButtons(state.Buttons, state.PointOfViewControllers);
                // DirectInput absolute axes normally use 0..65535. Invert Y so up remains positive.
                var lx = NormalizeAxis(state.X);
                var ly = (short)-NormalizeAxis(state.Y);
                var rx = NormalizeAxis(state.RotationX);
                var ry = (short)-NormalizeAxis(state.RotationY);
                if (buttons != PadButtons.None || Math.Abs((int)lx) > 3500 || Math.Abs((int)ly) > 3500 || Math.Abs((int)rx) > 3500 || Math.Abs((int)ry) > 3500)
                {
                    _selectedDevice = (_selectedDevice + i) % _directDevices.Count;
                    return new PadState(buttons, lx, ly, rx, ry, 0, 0) { IsConnected = true };
                }

                // A connected, idle joystick is still a valid controller. Keep the first enumerated device.
                if (i == 0)
                {
                    _selectedDevice = (_selectedDevice + i) % _directDevices.Count;
                    return new PadState(buttons, lx, ly, rx, ry, 0, 0) { IsConnected = true };
                }
            }
            catch (Exception ex)
            {
                DirectInputError = ex.Message;
                _needsRefresh = true;
            }
        }
        return PadState.Empty;
    }

    private static PadButtons MapButtons(bool[]? source, int[]? povs)
    {
        var result = PadButtons.None;
        if (source is not null)
        {
            // Map common DirectInput controls first and retain extra HID buttons so the user can
            // learn non-standard Switch/Firefly controls without guessing their device-specific order.
            PadButtons[] map = [PadButtons.A, PadButtons.B, PadButtons.X, PadButtons.Y,
                PadButtons.LeftShoulder, PadButtons.RightShoulder, PadButtons.Back, PadButtons.Start,
                PadButtons.LeftThumb, PadButtons.RightThumb,
                PadButtons.DirectInputButton11, PadButtons.DirectInputButton12, PadButtons.DirectInputButton13,
                PadButtons.DirectInputButton14, PadButtons.DirectInputButton15, PadButtons.DirectInputButton16,
                PadButtons.DirectInputButton17, PadButtons.DirectInputButton18, PadButtons.DirectInputButton19,
                PadButtons.DirectInputButton20, PadButtons.DirectInputButton21, PadButtons.DirectInputButton22,
                PadButtons.DirectInputButton23, PadButtons.DirectInputButton24];
            for (var i = 0; i < Math.Min(source.Length, map.Length); i++)
                if (source[i]) result |= map[i];
        }

        if (povs is { Length: > 0 })
        {
            var angle = povs[0];
            if (angle >= 0 && angle < 36000)
            {
                if (angle >= 33750 || angle < 2250 || angle is >= 2250 and < 6750) result |= PadButtons.DpadUp;
                if (angle is >= 6750 and < 11250 or >= 11250 and < 15750) result |= PadButtons.DpadRight;
                if (angle is >= 15750 and < 20250 or >= 20250 and < 24750) result |= PadButtons.DpadDown;
                if (angle is >= 24750 and < 29250 or >= 29250 and < 33750) result |= PadButtons.DpadLeft;
            }
        }
        return result;
    }

    private static short NormalizeAxis(int value)
    {
        var normalized = ((value - 32767.5) / 32767.5) * short.MaxValue;
        return (short)Math.Clamp((int)Math.Round(normalized), short.MinValue, short.MaxValue);
    }

    private void DisposeDevices()
    {
        foreach (var device in _directDevices)
        {
            try { device.Unacquire(); } catch { }
            try { device.Dispose(); } catch { }
        }
        _directDevices.Clear();
    }

    public static string FormatButtons(PadButtons buttons) => XInputController.FormatButtons(buttons);

    public void Dispose()
    {
        DisposeDevices();
        try { _directInput?.Dispose(); } catch { }
        _directInput = null;
    }
}
