using Studio;

// aRigStudio.Cli run <instructions.txt>
// Carries out the instructions with no window. See Docs/NoMouseMode.md.
if (args.Length == 2 && args[0] == "run")
{
    if (!File.Exists(args[1])) { Console.Error.WriteLine("Cannot find " + args[1]); return 1; }
    return Session.RunAndReport(args[1], Console.WriteLine);
}
Console.WriteLine("Use: aRigStudio.Cli run <instructions.txt>");
Console.WriteLine("The instructions are described in Docs/NoMouseMode.md.");
return args.Length == 0 ? 0 : 1;
