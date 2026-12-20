using NekoTrace.Cli;
using System.Text;

// Sets the console to UTF-8, so a Windows console shows the µs, × and → in the server's output instead of mojibake.
// The output itself is copied as raw bytes through Console.OpenStandardOutput,
// so a pipe receives the server's UTF-8 unchanged either way.
// Setting the encoding throws when no console is attached, and then the encoding does not matter.
try
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
catch (IOException)
{
}

return await NekoTraceCli.Create().Parse(args).InvokeAsync();
