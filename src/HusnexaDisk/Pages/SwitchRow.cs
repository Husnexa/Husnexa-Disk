using System.ComponentModel;
using static HusnexaDisk.Core.Words;

namespace HusnexaDisk.Pages;

/// <summary>A line that can be switched on and off. <paramref name="change"/> returns false when Windows did not allow it.</summary>
public sealed class SwitchRow(string name, string about, string note, string tip, string? file, bool on, bool canChange, Func<bool, bool> change) : INotifyPropertyChanged
{
    private bool _on = on;
    public string Name => Ltr(name);
    public string About => about;
    public string Note => note;
    public string Tip => Ltr(tip);
    public string? File => file;
    public bool CanChange => canChange;
    public string State => _on ? T("On") : T("Off");

    public bool On
    {
        get => _on;
        set
        {
            if (value == _on || !canChange) return;
            if (change(value)) _on = value;
            PropertyChanged?.Invoke(this, new(null)); // also puts the tick back when it did not work
        }
    }

    public override string ToString() => Speech.Join(Name, State, About, Note);
    public event PropertyChangedEventHandler? PropertyChanged;
}
