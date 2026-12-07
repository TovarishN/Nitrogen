# C# 11 raw-string oracle

Run with .NET 10 using `dotnet run --project Oracle.csproj`. The console project pins Roslyn 5.0.0, matching CSNitrogen's oracle project, and parses the fixtures in C# 11 mode. A mismatch in acceptance or in the selected interpolation and raw text spans results in a nonzero exit code.
