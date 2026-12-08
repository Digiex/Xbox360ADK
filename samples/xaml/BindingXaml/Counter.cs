// The view model: what the view shows, raising PropertyChanged when it changes so the bindings update. Nothing in it
// knows about the view.
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace BindingXaml;

public sealed class Counter : INotifyPropertyChanged
{
    public const int Most = 20;

    int count;
    string last = "nothing yet";

    public event PropertyChangedEventHandler PropertyChanged;

    public int Count
    {
        get => count;
        set
        {
            if (Set(ref count, System.Math.Clamp(value, 0, Most)))
            {
                Changed(nameof(Summary));
                Changed(nameof(BarWidth));
                Changed(nameof(IsFull));
            }
        }
    }

    public string LastButton
    {
        get => last;
        set => Set(ref last, value);
    }

    public string Summary => $"{Count} of {Most}";
    public double BarWidth => 600.0 * Count / Most;
    public bool IsFull => Count == Most;

    bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (Equals(field, value))
            return false;
        field = value;
        Changed(name);
        return true;
    }

    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
