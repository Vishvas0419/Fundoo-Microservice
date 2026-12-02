FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY . .

RUN dotnet restore "src/ApiGateway/Fundoo.ApiGateway/Fundoo.ApiGateway.csproj"

RUN dotnet publish "src/ApiGateway/Fundoo.ApiGateway/Fundoo.ApiGateway.csproj" \
    -c Release -o /app/publish --no-restore
RUN rm -f /app/publish/ocelot.json
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Fundoo.ApiGateway.dll"]
