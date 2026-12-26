using System.Xml.Linq;

namespace BetterSaves.Tests.Installation;

internal static class InstallerSources
{
    public static readonly XNamespace WIX_NAMESPACE = "http://wixtoolset.org/schemas/v4/wxs";

    private const string INSTALLER_DIRECTORY_NAME = "Installer";
    private const string PACKAGE_FILE_NAME = "Package.wxs";
    private const string INSTALLER_PROJECT_FILE_NAME = "BetterSaves.Installer.wixproj";
    private const string PROGRAM_PROJECTS_DIRECTORY_NAME = "ProgramProjects";
    private const string WATCHER_PROJECT_FILE_NAME = "BetterSaves.Watcher.csproj";
    private const string COMMAND_LINE_PROJECT_FILE_NAME = "BetterSaves.Cli.csproj";
    private const string PROPERTY_GROUP_ELEMENT = "PropertyGroup";
    private const string CONDITION_ATTRIBUTE = "Condition";
    private const string ASSEMBLY_NAME_PROPERTY = "AssemblyName";
    private const string APPLICATION_ICON_PROPERTY = "ApplicationIcon";
    private const string BUILD_FILES_DIRECTORY_PROPERTY = "IntermediateOutputPath";
    private const string PROGRAM_FILE_EXTENSION = ".exe";
    private const string PUBLISHED_FILE_ELEMENT = "ResolvedFileToPublish";
    private const string PUBLISHED_NAME_ATTRIBUTE = "RelativePath";

    public static string WatcherFileName =>
        ReadProjectProperty(Path.Combine(PROGRAM_PROJECTS_DIRECTORY_NAME, WATCHER_PROJECT_FILE_NAME), ASSEMBLY_NAME_PROPERTY) + PROGRAM_FILE_EXTENSION;

    public static string CommandLineFileName =>
        ReadProjectProperty(Path.Combine(PROGRAM_PROJECTS_DIRECTORY_NAME, COMMAND_LINE_PROJECT_FILE_NAME), ASSEMBLY_NAME_PROPERTY) + PROGRAM_FILE_EXTENSION;

    public static string ProgramIconFileName =>
        Path.GetFileName(ReadProjectProperty(Path.Combine(PROGRAM_PROJECTS_DIRECTORY_NAME, WATCHER_PROJECT_FILE_NAME), APPLICATION_ICON_PROPERTY));

    public static string[] DotnetLicenceFileNames =>
    [
        .. LoadProject(Path.Combine(PROGRAM_PROJECTS_DIRECTORY_NAME, WATCHER_PROJECT_FILE_NAME))
            .Descendants(PUBLISHED_FILE_ELEMENT)
            .Select(static file => ReadAttribute(file, PUBLISHED_NAME_ATTRIBUTE))
    ];

    public static string InstallerBuildFilesDirectoryPath =>
        ReadProjectProperty(Path.Combine(INSTALLER_DIRECTORY_NAME, INSTALLER_PROJECT_FILE_NAME), BUILD_FILES_DIRECTORY_PROPERTY);

    public static XDocument LoadPackage() =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, INSTALLER_DIRECTORY_NAME, PACKAGE_FILE_NAME));

    public static string ReadAttribute(XElement element, string attributeName) =>
        element.Attribute(attributeName)?.Value ?? throw new InvalidDataException($"{element.Name.LocalName} has no {attributeName}.");

    private static XDocument LoadProject(string projectFilePath) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, projectFilePath));

    private static string ReadProjectProperty(string projectFilePath, string propertyName) =>
        LoadProject(projectFilePath)
            .Descendants(PROPERTY_GROUP_ELEMENT)
            .Where(static propertyGroup => propertyGroup.Attribute(CONDITION_ATTRIBUTE) is null)
            .Elements(propertyName)
            .Single()
            .Value;
}
