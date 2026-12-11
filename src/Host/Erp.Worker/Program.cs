var builder = Host.CreateApplicationBuilder(args);

// Consumidores de colas y trabajos (Wolverine) se registran aquí en pasos posteriores.

var host = builder.Build();
await host.RunAsync();
