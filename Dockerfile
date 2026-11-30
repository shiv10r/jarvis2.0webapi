# Jarvis API image (used by Render's free tier). Build: docker build -t jarvis-api .   Run: docker run -p 8080:8080 jarvis-api
# No secrets are baked in: keys and tokens arrive as environment variables at run time.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
RUN dotnet publish src/Jarvis.Api/Jarvis.Api.csproj -c Release -o /app/publish --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS run
WORKDIR /app
RUN useradd --system --no-create-home jarvis && mkdir -p /data/workspace /data/runs && chown -R jarvis /data
COPY --from=build /app/publish ./
USER jarvis
ENV ASPNETCORE_URLS=http://+:8080 \
    Jarvis__Environment=production \
    Jarvis__WorkspaceRoot=/data/workspace \
    Jarvis__DataDir=/data/runs
EXPOSE 8080
ENTRYPOINT ["dotnet", "Jarvis.Api.dll"]
