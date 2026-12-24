// Gera um arquivo parecido com um banco de dados, para o benchmark.
// Uso: dotnet run bench/gen-data.cs -- <arquivo> <GB>
// Cada bloco depende só do seu número: o mesmo tamanho gera sempre o mesmo arquivo.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text;

if (args.Length != 2 || !double.TryParse(args[1], CultureInfo.InvariantCulture, out var gb) || gb <= 0)
{
    Console.Error.WriteLine("Uso: dotnet run bench/gen-data.cs -- <arquivo> <GB>");
    return 2;
}

const int Block = 4 << 20, Page = 8 << 10;
var total = (long)(gb * (1L << 30));
string[] names = ["ana", "bruno", "carla", "diego", "elisa", "fabio", "gabriela", "heitor", "isabela", "joao", "karina", "lucas", "marina", "nelson", "olivia", "paulo"];
string[] words = ["pedido", "cliente", "entrega", "pagamento", "cancelado", "aprovado", "pendente", "estoque", "nota", "fiscal", "produto", "desconto", "frete", "boleto", "cartao", "endereco"];

// CreateNew: nunca sobrescreve um arquivo existente.
using var output = new FileStream(args[0], FileMode.CreateNew, FileAccess.Write, FileShare.None, Block);
var clock = Stopwatch.StartNew();
var pending = new Queue<Task<byte[]>>();
long next = 0, written = 0, reported = 0;

while (written < total)
{
    while (pending.Count < Environment.ProcessorCount && next * Block < total)
    {
        var index = next++;
        pending.Enqueue(Task.Run(() => Build(index)));
    }

    var data = await pending.Dequeue();
    var count = (int)Math.Min(data.Length, total - written);
    output.Write(data, 0, count);
    written += count;

    if (written - reported >= 1L << 30 || written == total)
    {
        reported = written;
        Console.WriteLine($"{written / (double)(1L << 30):F1} de {gb} GB, {written / clock.Elapsed.TotalSeconds / (1 << 20):F0} MB/s");
    }
}

return 0;

byte[] Build(long block)
{
    var random = new Random(unchecked((int)block * 7919 + 17));
    var data = new byte[Block];
    var hash = new byte[16];
    var row = block * 100_000;

    for (var page = 0; page < Block; page += Page)
    {
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(page), block * (Block / Page) + page / Page);
        var at = page + 16;

        // Registros até quase encher a página; o resto fica zerado, como num banco.
        while (at < page + Page - 256)
        {
            random.NextBytes(hash);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(at), ++row);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(at + 8), 1_700_000_000 + row * 3);
            BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(at + 16), random.Next(100, 1_000_000) / 100.0);
            at += 24;
            var name = names[random.Next(names.Length)];
            var text = $"{name}.{random.Next(100000)}@exemplo.com|{words[random.Next(words.Length)]} {words[random.Next(words.Length)]} {words[random.Next(words.Length)]}|{Convert.ToHexStringLower(hash)}|";
            at += Encoding.ASCII.GetBytes(text, data.AsSpan(at));
        }
    }

    return data;
}
