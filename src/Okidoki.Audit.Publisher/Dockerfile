FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/ src/
RUN dotnet restore src/Okidoki.Audit.Publisher/Okidoki.Audit.Publisher.csproj
RUN dotnet publish src/Okidoki.Audit.Publisher/Okidoki.Audit.Publisher.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Okidoki.Audit.Publisher.dll"]
