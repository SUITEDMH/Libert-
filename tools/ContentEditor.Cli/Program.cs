using Libert.Content.Cli;

// Internal CLI over the content editor. A mutating command runs the whole
// catalog rule set before writing, so a refused command leaves the file
// untouched, and the exit code is 0 on success and 1 on any refusal.
// This file only parses and dispatches: each command lives in its own file, so
// adding a verb never turns the entry point into a monolith.
return CommandLine.TryParse(args, out var commandLine)
    ? commandLine.Run()
    : CommandLine.ShowUsage();
