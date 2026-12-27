using System.Text;
using Rede.Net.Cli;

// Bindings write UTF-8, so a console has to read it as such. Its setting outlives this process, so put it back.
var encoding = Console.OutputEncoding;
var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
Console.OutputEncoding = utf8;
try
{
    using var stdout = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
    using var stderr = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true, NewLine = "\n" };
    return CliApp.Run(args, stdout, stderr);
}
finally
{
    Console.OutputEncoding = encoding;
}
