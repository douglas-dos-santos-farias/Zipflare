using System;
using System.IO;
using System.Linq;
using System.Text;
using Zipflare.Client;

const string Password = "s3cr3t Pass!";

try
{
    // The worst case on .NET Framework: a byte order mark in front of the password.
    Console.InputEncoding = Encoding.UTF8;
}
catch (IOException)
{
    // No console to set it on.
}

var work = Path.Combine(Path.GetTempPath(), "zipflare smoke " + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(work);
try
{
    var input = Path.Combine(work, "input.bin");
    var data = new byte[1 << 20];
    new Random(1).NextBytes(data);
    File.WriteAllBytes(input, data);

    var client = new ZipflareClient();
    var archive = Path.Combine(work, "x.zip");
    var output = Path.Combine(work, "out");
    await client.CompressAsync(new[] { input }, archive, new CompressOptions { Password = Password });
    await client.ExtractAsync(archive, output, new ExtractOptions { Password = Password });

#if NETFRAMEWORK
    // Loaded from memory, as embedding and plugin hosts do: the assembly has no location.
    var loaded = System.Reflection.Assembly.Load(File.ReadAllBytes(typeof(ZipflareClient).Assembly.Location));
    var type = loaded.GetType(typeof(ZipflareClient).FullName!, throwOnError: true)!;
    var list = type.GetMethod("ListAsync")!;
    await (System.Threading.Tasks.Task)list.Invoke(
        Activator.CreateInstance(type, new object?[] { null }), new object[] { archive, System.Threading.CancellationToken.None })!;
#endif

    var same = data.SequenceEqual(File.ReadAllBytes(Path.Combine(output, "input.bin")));
    Console.WriteLine(same ? "ok" : "The extracted bytes differ.");
    return same ? 0 : 1;
}
finally
{
    Directory.Delete(work, recursive: true);
}
