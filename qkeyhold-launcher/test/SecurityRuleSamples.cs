using System.Data;
using System.Diagnostics;
using System.IO.Compression;
using System.Linq.Expressions;
using System.Net.Security;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Xsl;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="SecurityRules"/> and never runs. The first word of a
/// name is the rule it breaks; <c>Allowed</c> breaks none.
/// </summary>
internal static class SecurityRuleSamples
{
    internal static string FilesRead(string path) => File.ReadAllText(path);

    internal static bool FilesAsked(string path) => Directory.Exists(path);

    internal static FileInfo FilesDescribed(string path) => new(path);

    internal static FileStream CreatesByMode(string path) => new(path, FileMode.Create);

    internal static async Task CreatesInAsync(string path)
    {
        await using var file = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );
    }

    internal static FileStream CreatesWithOptions(string path, FileStreamOptions options) =>
        new(path, options);

    internal static StreamReader FilesOpenedAsText(string path) => new(path);

    internal static void CreatesWithText(string path) => File.WriteAllText(path, "");

    internal static void CreatesByCopy(string path) => File.Copy(path, path);

    internal static FileStream CreatesFile(string path) => File.Create(path);

    internal static DirectoryInfo CreatesFolder(string path) => Directory.CreateDirectory(path);

    internal static StreamWriter CreatesWriter(string path) => new(path, append: true);

    internal static void CreatesFromArchive(string path) => ZipFile.ExtractToDirectory(path, path);

    internal static FileStream FolderAccessCreated(Core.Util.Os.OsTraits os, string path) =>
        os.CreateWithFolderAccess(path, path);

    internal static void FolderAccessWritten(Core.Util.Os.OsTraits os, string path) =>
        Core.IO.AtomicFile.WriteWithFolderAccess(path, _ => { }, os, default);

    internal static Process? StartsProgram(ProcessStartInfo start) => Process.Start(start);

    internal static ProcessStartInfo StartsLater(string path) => new(path, ["argument"]);

    internal static ProcessStartInfo ShellArguments(string text) => new("tool", text);

    internal static void ShellProperty(ProcessStartInfo start) => start.UseShellExecute = true;

    internal static void ShellText(ProcessStartInfo start, string text) => start.Arguments = text;

    internal static Process ShellStart(string text) => Process.Start("tool", text);

    internal static HttpClientHandler CertificateAcceptedByHandler() =>
        new() { ServerCertificateCustomValidationCallback = (_, _, _, _) => true };

    internal static HttpClientHandler CertificateAcceptedByName() =>
        new()
        {
            ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        };

#pragma warning disable CA5359 // The defect the rule must find.
    internal static SslStream CertificateAcceptedByStream(Stream stream) =>
        new(stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
#pragma warning restore CA5359

    internal static void CertificateFlags(X509ChainPolicy policy) =>
        policy.VerificationFlags = X509VerificationFlags.AllFlags;

    internal static nint NativeMemory(int size) => Marshal.AllocHGlobal(size);

    internal static nint NativeLibraryByName(string name) => NativeLibrary.Load(name);

    internal static ref byte NativeReference(ReadOnlySpan<byte> bytes) =>
        ref MemoryMarshal.GetReference(bytes);

    internal static Vector128<byte> NativeVector(ref byte first) => Vector128.LoadUnsafe(ref first);

    internal static void NativeVectorTarget(Vector128<byte> value, ref byte first) =>
        value.StoreUnsafe(ref first);

    internal static object? DynamicType(string name) =>
        Activator.CreateInstance(Type.GetType(name)!);

    internal static Assembly DynamicAssembly(string path) => Assembly.LoadFrom(path);

    internal static object? DynamicCall(MethodInfo method) => method.Invoke(null, null);

    internal static Delegate DynamicExpression(LambdaExpression code) => code.Compile();

    internal static StreamWriter CreatesWriterWithOptions(string path, FileStreamOptions options) =>
        new(path, options);

    internal static async Task FilesByStyleSheetInAsync(string path)
    {
        await Task.Yield();
        new XslCompiledTransform().Load(path);
    }

#pragma warning disable CA5366, CA2351, CA3075 // The defect the rule must find.
    internal static void FilesByDataSet(DataSet data, string path) => data.ReadXml(path);

    internal static void FilesByTable(DataTable data, string path) => data.ReadXmlSchema(path);
#pragma warning restore CA5366, CA2351, CA3075

    internal static void CreatesByDataSet(DataSet data, string path) => data.WriteXml(path);

    internal static async Task<X509Certificate2> FilesByCertificateInAsync(string path)
    {
        await Task.Yield();
        return X509CertificateLoader.LoadCertificateFromFile(path);
    }

    internal static object FilesByKeyStore(string path) =>
        X509CertificateLoader.LoadPkcs12FromFile(path, null);

    internal static object FilesByPem(string path) => X509Certificate2.CreateFromPemFile(path);

#pragma warning disable SYSLIB0057 // The defect the rule must find.
    internal static object FilesByOldCertificate(string path) => new X509Certificate2(path);
#pragma warning restore SYSLIB0057

    internal static XmlReader FilesByXml(string path) => XmlReader.Create(path);

    internal static async Task<Bitmap> FilesByPictureInAsync(string path)
    {
        await Task.Yield();
        return new Bitmap(path);
    }

    internal static async Task<Stream> FilesByChoice(IStorageFile file) =>
        await file.OpenReadAsync();

    internal static XmlWriter CreatesXml(string path) => XmlWriter.Create(path);

    internal static void CreatesPicture(Bitmap picture, string path) =>
        picture.Save(path, new PngBitmapEncoderOptions());

    internal static async Task<Stream> CreatesByChoiceInAsync(IStorageFile file)
    {
        await Task.Yield();
        return await file.OpenWriteAsync();
    }

    internal static StreamReader AllowedText(Stream stream) => new(stream);

    internal static string AllowedPath(string folder) => Path.Combine(folder, "logs");

    internal static T AllowedCreation<T>()
        where T : new() => new();
}
