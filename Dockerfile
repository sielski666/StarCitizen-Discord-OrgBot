# The C# org bot (csharp/: core + every add-on module) as a Linux container, for Fly.io or any Docker host.
# Build from the repository root:  docker build -t orgbot .
# Settings come from ORGBOT_* environment variables (see fly.toml and csharp/docs/FLY.md); never bake the token in.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY csharp/ .
RUN dotnet publish src/OrgBot.Core -c Release -o /app \
 && for project in modules/*/*.csproj; do \
      name="$(basename "$project" .csproj)"; \
      dotnet publish "$project" -c Release -o "/app/modules/$name"; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# Listen on all interfaces inside the container; keep the database on the mounted volume.
ENV ORGBOT_Urls=http://0.0.0.0:8080 \
    ORGBOT_Data__Directory=/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "OrgBot.dll"]
