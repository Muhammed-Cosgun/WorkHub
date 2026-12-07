FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore WorkHub.sln
RUN dotnet publish src/WorkHub.Api/WorkHub.Api.csproj -c Release -o /out/api --no-restore
RUN dotnet publish src/WorkHub.DbMigrator/WorkHub.DbMigrator.csproj -c Release -o /out/migrator --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
RUN mkdir -p /var/lib/workhub/dp-keys && chown -R $APP_UID:$APP_UID /var/lib/workhub
WORKDIR /app
COPY --from=build /out/api .
COPY --from=build /out/migrator /app/migrator
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "WorkHub.Api.dll"]
