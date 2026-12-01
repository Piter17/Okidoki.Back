# Okidoki audit publisher

Regionalny worker pobiera wpisy z SQL `AuditOutbox`, publikuje skompresowane
obiekty `JSONL.gz` do prywatnego bucketu S3/R2, a po potwierdzeniu uploadu usuwa
rekordy outboxa. API nie łączy się z bucketem.

## Przepływ

```mermaid
flowchart LR
    Client[Klient] --> API[Okidoki.Api]
    API -->|atomowo dla success| Outbox[(SQL AuditOutbox)]
    API -->|osobna transakcja dla failed/denied| Outbox

    Publisher[Okidoki.Audit.Publisher]
    Outbox -->|claim i lease| Publisher
    Publisher -->|JSONL.gz z tym samym BatchId| S3[(Regionalny S3/R2)]
    Publisher -->|delete po potwierdzonym PUT| Outbox
    Publisher -->|lifecycle 90 dni| S3
    Investigator[Narzędzie query] -->|List/Get bez SQL| S3
```

API potrzebuje tylko `ConnectionStrings:AppDb`; nie zna endpointu bucketu i nie
czeka na upload. Publisher potrzebuje jednocześnie SQL i regionalnego S3/R2:

| Proces | SQL | S3/R2 |
| --- | --- | --- |
| API | zapis `AuditOutbox` w transakcji komendy | nie używa |
| Publisher | odczyt, claim, lease, retry i usunięcie po uploadzie | upload, startup access check i lifecycle |
| Polecenie `query` | nie używa | listowanie i odczyt obiektów |

## Startup publishera

Startup odbywa się przed uruchomieniem pętli claim:

1. DataAnnotations i walidatory `IOptions` sprawdzają wymagane pola i zakresy.
2. `AuditPublisherInitializer` wykonuje `HeadBucket`, żeby sprawdzić endpoint,
   poświadczenia, nazwę bucketu i rzeczywisty dostęp.
3. Ten sam initializer sprawdza połączenie z SQL oraz możliwość odczytu tabeli
   `AuditOutbox`.
4. Installer lifecycle ustawia regionalny prefix i 90-dniową retencję.
5. Dopiero po wszystkich krokach host uruchamia `AuditOutboxWorker`.

Jeżeli którykolwiek krok nie powiedzie się, host nie zaczyna claimować batchy.
To odróżnia błąd wdrożenia od błędu pojedynczego batcha. `PublishAsync` nadal
sprawdza pusty batch, zgodność środowiska/regionu pomiędzy zdarzeniami i wersję
schematu, ale nie powtarza sprawdzania globalnej konfiguracji procesu.

## Konfiguracja

Wymagane ustawienia:

```text
ConnectionStrings:AppDb
Audit:Environment
Audit:Region
Audit:S3:ServiceUrl
Audit:S3:BucketName
Audit:S3:AccessKeyId
Audit:S3:SecretAccessKey
```

Opcjonalne ustawienia:

```text
Audit:S3:AuthenticationRegion=auto
Audit:S3:RetentionDays=90
Audit:Publisher:BatchSize=200
Audit:Publisher:LeaseSeconds=120
Audit:Publisher:IdleDelaySeconds=5
Audit:Publisher:MaxAttempts=10
```

Bucket musi być dedykowany logom audytowym. Przy starcie worker zastępuje jego
konfigurację lifecycle jedną regułą dla swojego prefixu regionalnego. Reguła
usuwa obiekty bieżące i wersje niebieżące po 90 dniach, domyślnie. Fizyczne
usunięcie może następować z opóźnieniem gwarantowanym przez providera.

Sekrety przekazuj przez konfigurację środowiska udostępnianą przez platformę
wdrożeniową; nie zapisuj ich w repozytorium.

## Uprawnienia

Minimum publishera:

- SQL: `SELECT`, `UPDATE` pól lease i `DELETE` opublikowanych rekordów;
- S3/R2: `ListBucket` używane przez `HeadBucket`, `PutObject` oraz
  `PutLifecycleConfiguration`;
- operacyjnie warto dodać uprawnienie do odczytu lifecycle, jeśli provider
  wymaga go przy diagnostyce.

Polecenie `query` potrzebuje `ListObjectsV2` i `GetObject`; nie potrzebuje SQL,
`PutObject` ani uprawnień do lifecycle.

## Uruchomienie

```shell
dotnet run --project src/Okidoki.Audit.Publisher
```

Każdy region korzysta z oddzielnej wartości `Audit:Region`, endpointu i bucketu.
W jednym regionie można uruchomić wiele replik workera; SQL lease i aplikacyjny
lock serializują claim batchy. Każdy batch ma stabilny `BatchId`, a ponowny
upload używa tego samego klucza obiektu.

## Regiony i wiele instancji

Każde wywołanie API zapisuje `Environment`, `Region`, `InstanceId` oraz wpis
audytowy w envelope outboxa. Przy współdzielonym SQL worker regionu `eu-west`
claimuje wyłącznie rekordy z `eu-west`; nie widzi rekordów `us-east`. Każdy
region używa własnego, dedykowanego bucketa. Jest to wymagane, ponieważ
`PutLifecycleConfiguration` zastępuje konfigurację lifecycle w buckecie, a nie
dopisuje do niej niezależnej reguły.

Wiele workerów dla tego samego regionu jest bezpieczne, ponieważ aplikacyjny
lock SQL oraz lease ograniczają równoczesny claim. Po crashu:

- przed uploadem batch zostaje ponowiony po wygaśnięciu lease;
- po uploadzie, ale przed acknowledgement, ten sam `BatchId` powoduje ponowny
  `PUT` na ten sam klucz;
- po acknowledgement outbox już nie zawiera opublikowanego batcha.

Trwale błędne payloady są kwarantannowane pojedynczo. Również batch, który
przekroczy `Audit:Publisher:MaxAttempts`, zostaje wyłączony z ponownych prób,
aby nie blokował nowszych wpisów regionu. Licznik
`okidoki.audit.outbox.quarantined` wymaga alertu operacyjnego i ręcznej
interwencji; quarantine jest jawny i nie oznacza usunięcia wpisu.

Zapis outcome’ów innych niż `Succeeded` nie korzysta z tokenu anulowania
żądania HTTP. Ma własny limit czasu i może zostać przerwany przez shutdown
procesu, dzięki czemu rozłączenie klienta nie usuwa wpisu `Denied` lub `Failed`.

## Odczyt archiwum

Worker ma tryb zapytania dla okresowego śledztwa:

```shell
dotnet run --project src/Okidoki.Audit.Publisher -- query \
  --from 2026-09-01T00:00:00Z \
  --to 2026-12-01T00:00:00Z \
  --action guild.member.kick
```

Dostępne filtry: `--actor-id`, `--action`, `--target-kind`, `--target-id`,
`--outcome`, `--from`, `--to`, `--before-id` i `--limit`. Wyniki są emitowane
jako JSON Lines, od najnowszych. Dla widoku wielu regionów uruchom polecenie
osobno na konfiguracji każdego regionu i scal wyniki po stronie narzędzia.

Tryb zapytania skanuje archiwum prefixu i jest przeznaczony do śledztw, nie do
częstych zapytań z interfejsu użytkownika.

## Obsługa awarii

- Retry używa exponential backoff i jittera.
- Batch opuszcza outbox dopiero po potwierdzonym uploadzie.
- Crash po uploadzie przed potwierdzeniem powoduje ponowny upload tego samego
  klucza.
- Crash po claimie powoduje ponowne przyjęcie batcha po wygaśnięciu lease.
- `okidoki.audit.outbox.pending`, `okidoki.audit.outbox.oldest_age_seconds` i
  `okidoki.audit.outbox.quarantined` oraz liczniki prób/błędów są przeznaczone
  do monitoringu.
