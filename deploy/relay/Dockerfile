FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish Dawntoll.Signal -c Release -o /signal
RUN echo '{"RelayOnly":true}' > Dawntoll.Web/wwwroot/appsettings.json && dotnet publish Dawntoll.Web -c Release -o /site

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /signal .
COPY --from=build /site/wwwroot ./wwwroot
ENTRYPOINT ["dotnet", "Dawntoll.Signal.dll"]
