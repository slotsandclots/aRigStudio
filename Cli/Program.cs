using Studio;

// aRigStudio.Cli run <instructions.txt>
// Carries out the instructions with no window. See Docs/NoMouseMode.md.
if (args is ["run", _] or ["run", _, Session.OutsideOutputOption])
{
    if (!File.Exists(args[1])) { Console.Error.WriteLine("Cannot find " + args[1]); return 1; }
    return Session.RunAndReport(args[1], Console.WriteLine, allowOutsideOutput: args.Length == 3);
}
Console.WriteLine($"Use: aRigStudio.Cli run <instructions.txt> [{Session.OutsideOutputOption}]");
Console.WriteLine("The instructions are described in Docs/NoMouseMode.md.");
return args.Length == 0 ? 0 : 1;
