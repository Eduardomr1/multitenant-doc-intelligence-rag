FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY Directory.Build.props DocIntel.sln ./
COPY src/DocIntel.Domain/DocIntel.Domain.csproj src/DocIntel.Domain/
COPY src/DocIntel.Application/DocIntel.Application.csproj src/DocIntel.Application/
COPY src/DocIntel.Infrastructure/DocIntel.Infrastructure.csproj src/DocIntel.Infrastructure/
COPY src/DocIntel.Api/DocIntel.Api.csproj src/DocIntel.Api/

RUN dotnet restore src/DocIntel.Api/DocIntel.Api.csproj

COPY src/ src/
RUN dotnet publish src/DocIntel.Api/DocIntel.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "DocIntel.Api.dll"]
