using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Threading;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>
/// The system's input method as the toolkit drives it. Each kind repeats the order of calls of
/// Avalonia 12.2.2, read in its source; the system itself is not there.
/// </summary>
internal abstract class InputMethodModel
{
    /// <summary>What the toolkit's own manager asked for: "on", "reset" and "off".</summary>
    internal List<string> Calls { get; } = [];

    /// <summary>The client the toolkit gave last.</summary>
    protected TextInputMethodClient? Client { get; private set; }

    /// <summary>Whether a window's keys go through the input method.</summary>
    internal abstract bool IsOn(object window);

    /// <summary>A window becomes active.</summary>
    /// <param name="window">The window.</param>
    /// <param name="told">Tells the toolkit's window.</param>
    internal abstract void Activate(object window, Action told);

    /// <summary>Creates a window that has this input method.</summary>
    internal Window CreateWindow()
    {
        var type = typeof(Window).Assembly.GetType("Avalonia.Platform.IWindowImpl")!;
        var platform = DispatchProxy.Create(type, typeof(Proxy));
        ((Proxy)platform).Connect(BareTopLevel.Platform(new Window()), this);
        return (Window)Activator.CreateInstance(typeof(Window), platform)!;
    }

    protected virtual void Follow() { }

    private void SetClient(TextInputMethodClient? client)
    {
        Calls.Add(client is null ? "off" : "on");
        Client = client;
        Follow();
    }

    /// <summary>
    /// Windows, <c>Imm32InputMethod</c>: one for the program. It works on the window that became
    /// active last, once the current message is over, by the client of that moment.
    /// </summary>
    internal sealed class Windows : InputMethodModel
    {
        private readonly HashSet<object> _off = [];
        private object? _current;

        internal override bool IsOn(object window) => !_off.Contains(window);

        internal override void Activate(object window, Action told)
        {
            told();
            _current = window;
        }

        /// <summary>The user changes the keyboard layout: <c>SetLanguageAndWindow</c>.</summary>
        internal void ChangeLanguage()
        {
            if (Client is not null)
            {
                _off.Remove(_current!);
            }
        }

        protected override void Follow() =>
            Dispatcher.UIThread.Post(() =>
            {
                if (_current is null)
                {
                    return;
                }
                if (Client is null)
                {
                    _off.Add(_current);
                }
                else
                {
                    _off.Remove(_current);
                }
            });
    }

    /// <summary>
    /// X11 with an XIM server, <c>XimInputMethod</c>: one for each window. It turns off only what
    /// it has turned on, and a new input context is on.
    /// </summary>
    internal sealed class Xim : InputMethodModel
    {
        private bool _context = true;
        private bool _windowActive;
        private bool _active;

        internal override bool IsOn(object window) => _context;

        internal override void Activate(object window, Action told)
        {
            told();
            _windowActive = true;
            Follow();
        }

        protected override void Follow()
        {
            var active = _windowActive && Client is not null;
            if (active != _active)
            {
                (_active, _context) = (active, active);
            }
        }
    }

#pragma warning disable CA1852 // The runtime derives from a proxy.
    /// <summary>The headless window, which answers the toolkit's request for an input method.</summary>
    public class Proxy : DispatchProxy
    {
        private object _window = null!;
        private object _method = null!;
        private InputMethodModel _model = null!;

        internal void Connect(object window, InputMethodModel model)
        {
            var method = DispatchProxy.Create<ITextInputMethodImpl, MethodProxy>();
            ((MethodProxy)(object)method).Model = model;
            (_window, _method, _model) = (window, method, model);
        }

        protected override object? Invoke(MethodInfo? called, object?[]? values)
        {
            if (called!.Name == "TryGetFeature" && Equals(values![0], typeof(ITextInputMethodImpl)))
            {
                return _method;
            }
            if (called.Name == "set_Activated" && values![0] is Action told)
            {
                values = [() => _model.Activate(this, told)];
            }
            return called.Invoke(_window, values);
        }
    }

    /// <summary>Takes the calls of the toolkit's manager.</summary>
    public class MethodProxy : DispatchProxy
    {
        internal InputMethodModel Model { get; set; } = null!;

        protected override object? Invoke(MethodInfo? called, object?[]? values)
        {
            if (called!.Name == "SetClient")
            {
                Model.SetClient((TextInputMethodClient?)values![0]);
            }
            else if (called.Name == "Reset")
            {
                Model.Calls.Add("reset");
            }
            return null;
        }
    }
#pragma warning restore CA1852
}
