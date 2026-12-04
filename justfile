set positional-arguments

ef *args:
    dotnet ef -p src/Okidoki.Infrastructure -s src/Okidoki.Api "$@"

dot *args:
    dotnet -p src/Okidoki.Infrastructure -s src/Okidoki.Api "$@"