# ---------- Stage 1: build ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json PayLink.slnx ./
COPY src/PayLink.MockBillers/PayLink.MockBillers.csproj src/PayLink.MockBillers/
RUN dotnet restore src/PayLink.MockBillers/PayLink.MockBillers.csproj

COPY src/PayLink.MockBillers/ src/PayLink.MockBillers/
RUN dotnet publish src/PayLink.MockBillers/PayLink.MockBillers.csproj -c Release -o /app/publish --no-restore

# ---------- Stage 2: run ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "PayLink.MockBillers.dll"]
