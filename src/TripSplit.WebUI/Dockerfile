# Контекст сборки - папка src/ (нужны соседние проекты и ../openapi/openapi.yaml)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY TripSplit.BusinessLogic/TripSplit.BusinessLogic.csproj TripSplit.BusinessLogic/
COPY TripSplit.DataAccess/TripSplit.DataAccess.csproj TripSplit.DataAccess/
COPY TripSplit.Logger/TripSplit.Logger.csproj TripSplit.Logger/
COPY TripSplit.WebUI/TripSplit.WebUI.csproj TripSplit.WebUI/
RUN dotnet restore TripSplit.WebUI/TripSplit.WebUI.csproj

COPY TripSplit.BusinessLogic/ TripSplit.BusinessLogic/
COPY TripSplit.DataAccess/ TripSplit.DataAccess/
COPY TripSplit.Logger/ TripSplit.Logger/
COPY TripSplit.WebUI/ TripSplit.WebUI/
RUN dotnet publish TripSplit.WebUI/TripSplit.WebUI.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
# Program.cs читает спецификацию по относительному пути "../openapi/openapi.yaml"
# от content root (WORKDIR) - раскладка внутри образа должна это сохранить.
COPY openapi/openapi.yaml /openapi/openapi.yaml

ENV ASPNETCORE_URLS=http://+:9090
EXPOSE 9090
ENTRYPOINT ["dotnet", "TripSplit.WebUI.dll"]
