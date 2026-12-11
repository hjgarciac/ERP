// Herramienta de migraciones: se ejecuta aparte, nunca al arrancar la app.
// Uso previsto: dotnet run --project tools/Erp.Migrator -- up

var command = args.Length > 0 ? args[0] : "help";

switch (command)
{
    case "up":
        Console.WriteLine("Erp.Migrator: aún no hay migraciones registradas.");
        return 0;
    default:
        Console.WriteLine("Uso: Erp.Migrator up");
        return command == "help" ? 0 : 1;
}
