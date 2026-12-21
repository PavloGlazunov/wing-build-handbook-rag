using System.Globalization;

namespace WingBuildHandbook.Tests.Fakes;

/// <summary>Sets the current culture of the running test and restores it on dispose, so a test can prove that output does not depend on it.</summary>
internal sealed class CultureScope : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentCulture;

    public CultureScope(string name) => CultureInfo.CurrentCulture = new CultureInfo(name);

    public void Dispose() => CultureInfo.CurrentCulture = _before;
}
