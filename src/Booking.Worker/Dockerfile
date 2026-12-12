# syntax=docker/dockerfile:1
# Build context: repository root (needs BuildingBlocks + root build props).

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore in its own layer so it is cached until a project file changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/BuildingBlocks/RailBook.BuildingBlocks.csproj src/BuildingBlocks/
COPY src/Messaging/RailBook.Messaging.csproj src/Messaging/
COPY src/Booking/RailBook.Booking.csproj src/Booking/
COPY src/Booking.Worker/RailBook.Booking.Worker.csproj src/Booking.Worker/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet restore src/Booking.Worker/RailBook.Booking.Worker.csproj

COPY src/BuildingBlocks/ src/BuildingBlocks/
COPY src/Messaging/ src/Messaging/
COPY src/Booking/ src/Booking/
COPY src/Booking.Worker/ src/Booking.Worker/
RUN --mount=type=cache,id=nuget,target=/root/.nuget/packages,sharing=locked \
    dotnet publish src/Booking.Worker/RailBook.Booking.Worker.csproj -c Release -o /app --no-restore /p:UseAppHost=false

# Chiseled = distroless Ubuntu: no shell, no package manager, non-root by default.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=1
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "RailBook.Booking.Worker.dll"]
