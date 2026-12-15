# Sparkplug B edge node simulator (UC-12 2.7). Build context: the repository root
# (docker build -f Server/Simulator/Dockerfile .): it builds Server/Sparkplug, the codec shared with the host.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["Directory.Build.props", "./"]
COPY ["Server/Sparkplug/Sparkplug.csproj", "Server/Sparkplug/"]
COPY ["Server/Simulator/Simulator.csproj", "Server/Simulator/"]
RUN dotnet restore "Server/Simulator/Simulator.csproj"
COPY Server/Sparkplug/ Server/Sparkplug/
COPY Server/Simulator/ Server/Simulator/
RUN dotnet publish "Server/Simulator/Simulator.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
# Scenario files: the shipped ones in /app/scenarios; mount your own and point SIMULATOR_SCENARIOS at them.
ENV SIMULATOR_SCENARIOS=/app/scenarios/ekkodale-hq.json \
    MQTT_HOST=iot-mqtt-mosquitto \
    MQTT_PORT=1883
# The non-root user of the .NET images.
USER $APP_UID
ENTRYPOINT ["dotnet", "Gaeco.IotMqtt.Simulator.dll"]
