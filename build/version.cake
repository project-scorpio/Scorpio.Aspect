using System.Globalization;
using System.Xml;

public class BuildVersion
{
    private readonly int _major;
    private readonly int _minor;
    private readonly int _patch;
    private readonly string _suffix;

    public BuildVersion(BuildContext context)
    {
        var versionFile = context.Context.File("./versions.props");
        var document = new XmlDocument();
        document.Load(versionFile.Path.FullPath);

        _major = ReadInt(document, "VersionMajor");
        _minor = ReadInt(document, "VersionMinor");
        _patch = ReadInt(document, "VersionPatch");
        _suffix = ReadString(document, "VersionSuffix");
        BuildNumber = context.Environment.BuildNumber;
    }

    public int BuildNumber { get; }

    public string GetVersionPrefix() => $"{_major}.{_minor}.{_patch}";

    // Tag builds keep the checked-in suffix; daily "dev" builds add -dev.<build>.
    public string GetVersionSuffix(bool isDaily)
    {
        var suffix = string.IsNullOrWhiteSpace(_suffix) ? string.Empty : _suffix;
        if (!isDaily)
        {
            return suffix;
        }

        return string.IsNullOrEmpty(suffix) ? $"dev.{BuildNumber}" : $"{suffix}-dev.{BuildNumber}";
    }

    public string GetVersion(bool isDaily)
    {
        var suffix = GetVersionSuffix(isDaily);
        return string.IsNullOrEmpty(suffix) ? GetVersionPrefix() : $"{GetVersionPrefix()}-{suffix}";
    }

    public string GetFileVersion() => $"{GetVersionPrefix()}.{BuildNumber}";

    private static int ReadInt(XmlDocument document, string propertyName)
    {
        var value = ReadString(document, propertyName);
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result))
        {
            throw new CakeException($"Version property '{propertyName}' must be an integer.");
        }
        return result;
    }

    private static string ReadString(XmlDocument document, string propertyName)
    {
        var node = document.DocumentElement?.SelectSingleNode("/Project/PropertyGroup/" + propertyName);
        if (node == null)
        {
            throw new CakeException($"Version property '{propertyName}' was not found in versions.props.");
        }
        return node.InnerText.Trim();
    }
}
