namespace ADOApi.Utilities;

public static class WiqlValue
{
    public static string Validate(string value)
    {
        // shortcut: reject quotes in WIQL filters, support quoted values after Azure-backed parser tests exist.
        if (value.Any(c => c is '\'' or '"' || char.IsControl(c)))
            throw new ArgumentException("WIQL filter values cannot contain quotes or control characters.");
        return value;
    }
}
