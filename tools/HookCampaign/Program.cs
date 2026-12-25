using Libert.Hooks;

// La campagne sans fenêtre : chaque hook du jeu, un par un, et un seul verdict.
//
//   dotnet run --project tools/HookCampaign -- --godot <chemin vers godot>
//   dotnet run --project tools/HookCampaign -- --godot godot --only collision --only resume
//
// Sans --godot, le nom "godot" est cherche dans le PATH.

var godot = "godot";
var only = new List<string>();
var projectPath = Path.GetFullPath(Path.Combine(
    AppContext.BaseDirectory, "..", "..", "..", "..", "..", "godot"));

for (var index = 0; index < args.Length; index++)
{
    switch (args[index])
    {
        case "--godot" when index + 1 < args.Length:
            godot = args[++index];
            break;
        case "--only" when index + 1 < args.Length:
            only.Add(args[++index]);
            break;
        case "--project" when index + 1 < args.Length:
            projectPath = Path.GetFullPath(args[++index]);
            break;
        case "--help" or "-h":
            Console.WriteLine("usage : HookCampaign [--godot <exe>] [--project <dossier godot>] [--only <hook>]...");
            Console.WriteLine("hooks : " + string.Join(", ", HookSpec.All.Select(hook => hook.Name)));
            return 0;
        default:
            Console.Error.WriteLine($"argument inconnu : {args[index]}");
            return 2;
    }
}

var selected = Campaign.Select(only);
if (!selected.IsSuccess)
{
    Console.Error.WriteLine(selected.Error);
    return 2;
}

if (!Directory.Exists(projectPath))
{
    Console.Error.WriteLine($"dossier du projet Godot introuvable : {projectPath}");
    return 2;
}

Console.WriteLine($"campagne : godot '{godot}', projet {projectPath}");
var runner = new ProcessHookRunner(godot, projectPath);
return await Campaign.RunAsync(selected.Value!, runner, Console.Out);
