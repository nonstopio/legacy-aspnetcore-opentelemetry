# Legacy.OpenTelemetry test host

This ASP.NET Core 2.1 sample references the local `Legacy.OpenTelemetry` project.

## Run

1. Restore and build `../../Legacy.OpenTelemetry.sln`.
2. Set the collector endpoint and credentials through environment variables:

   ```text
   Observability__ExportEnabled=true
   Observability__Otlp__Endpoint=https://your-collector.example
   Observability__Otlp__Headers=Authorization=Bearer <token>
   ```

   For a collector running over HTTP on the local machine only, also set
   `ASPNETCORE_ENVIRONMENT=Development` and
   `Observability__Otlp__AllowInsecureHttp=true`. The package rejects HTTP
   endpoints in every other environment.

3. Run the host:

   ```text
   dotnet run --project Legacy.OpenTelemetry.TestHost/Legacy.OpenTelemetry.TestHost.csproj
   ```

4. Request any path, such as `http://localhost:5000/test`. Each request writes a correlated log and creates a trace activity.

Keep OTLP credentials outside `appsettings.json`.
