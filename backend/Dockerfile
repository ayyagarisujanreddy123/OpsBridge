FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY backend/OpsBridge.Api.csproj backend/
RUN dotnet restore backend/OpsBridge.Api.csproj
COPY backend/ backend/
RUN dotnet publish backend/OpsBridge.Api.csproj -c Release -o /app/publish --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 5000
ENV ASPNETCORE_URLS=http://+:5000
ENTRYPOINT ["dotnet", "OpsBridge.Api.dll"]
