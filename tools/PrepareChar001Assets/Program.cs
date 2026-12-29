using Libert.Characters;

// Prepare the exact bytes that Godot must ship. This is deliberately a build
// step, not a runtime download or a second sprite generator.
//
//   dotnet run --project tools/PrepareChar001Assets -- \
//       --source assets/characters/CHAR-001 \
//       --output godot/assets/characters/CHAR-001

var source = "assets/characters/CHAR-001";
var output = "godot/assets/characters/CHAR-001";

for (var index = 0; index < args.Length; index++)
{
    switch (args[index])
    {
        case "--source" when index + 1 < args.Length:
            source = args[++index];
            break;
        case "--output" when index + 1 < args.Length:
            output = args[++index];
            break;
        case "--help" or "-h":
            Console.WriteLine("usage : PrepareChar001Assets [--source <dossier>] [--output <dossier>]");
            return 0;
        default:
            Console.Error.WriteLine($"argument inconnu ou incomplet : {args[index]}");
            return 2;
    }
}

var result = Char001AssetPackager.Prepare(source, output);
if (result.IsFailure)
{
    Console.Error.WriteLine($"CHAR-001 : {result.Error?.Code} - {result.Error?.Message}");
    return 1;
}

Console.WriteLine($"CHAR-001 : {result.Value.SpriteFiles} sprites préparés "
    + $"({result.Value.Bytes} octets) dans {Path.GetFullPath(output)}");
return 0;
