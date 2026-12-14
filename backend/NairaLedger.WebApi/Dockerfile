# Runtime stage: TLS terminates at the ALB, so only HTTP/8080 is exposed.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
USER $APP_UID
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0
EXPOSE 8080

# Restore separately so dependency layers remain cached between source changes.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["NairaLedger.WebApi/NairaLedger.WebApi.csproj", "NairaLedger.WebApi/"]
COPY ["NairaLedger.Application/NairaLedger.Application.csproj", "NairaLedger.Application/"]
COPY ["NairaLedger.Domain/NairaLedger.Domain.csproj", "NairaLedger.Domain/"]
COPY ["NairaLedger.Infrastructure/NairaLedger.Infrastructure.csproj", "NairaLedger.Infrastructure/"]
RUN dotnet restore "./NairaLedger.WebApi/NairaLedger.WebApi.csproj"
COPY . .
WORKDIR "/src/NairaLedger.WebApi"
RUN dotnet publish "./NairaLedger.WebApi.csproj" \
    -c $BUILD_CONFIGURATION \
    --no-restore \
    -o /app/publish \
    /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "NairaLedger.WebApi.dll"]
