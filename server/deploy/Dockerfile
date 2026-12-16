# Runtime-only image built on the VPS from the prebuilt release (no SDK needed: small and fast).
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY server/ .
ENV ASPNETCORE_URLS=http://+:8080
USER app
ENTRYPOINT ["dotnet", "IslandSurvival.Server.dll"]
