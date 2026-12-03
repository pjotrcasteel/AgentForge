FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/TokenBudget.Domain/ src/TokenBudget.Domain/
COPY src/TokenBudget.Application/ src/TokenBudget.Application/
COPY src/TokenBudget.Billing/ src/TokenBudget.Billing/
COPY src/TokenBudget.Cloud/ src/TokenBudget.Cloud/
RUN dotnet publish src/TokenBudget.Cloud/TokenBudget.Cloud.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "TokenBudget.Cloud.dll"]
