# Build from repository root:  docker build -f server/Dockerfile -t island-survival-server .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY shared/ shared/
COPY server/IslandSurvival.Server/ server/IslandSurvival.Server/
RUN dotnet publish server/IslandSurvival.Server/IslandSurvival.Server.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "IslandSurvival.Server.dll"]
