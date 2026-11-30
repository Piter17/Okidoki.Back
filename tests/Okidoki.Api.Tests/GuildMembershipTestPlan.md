# Plan weryfikacji: hierarchia i usuwanie członków gildii

Nie dublować scenariuszy z [GuildRoleHierarchyTests](GuildRoleHierarchyTests.cs).
Najpierw uruchomić istniejące przypadki hierarchii i współbieżności, następnie uzupełnić:

- **Polityka (bez EF):** właściciel może wyrzucić innego członka, ale nie siebie.
  Administrator nie omija hierarchii celu. Moderator z `KickUser` może usunąć
  wyłącznie członka o niższym priorytecie. Sprawdzić również uprawnienie
  odziedziczone z `everyone`, nieobecny cel i brak członkostwa aktora.
- **SQL i współbieżność:** zachować `KickRechecksPermissionsAfterWaitingForGuildMutation`.
  Dodać awans celu podczas oczekiwania na blokadę oraz równoczesny kick i leave
  tego samego członka. Tylko jedna operacja powinna zgłosić usunięcie.
- **Atomowość:** odmowa oraz rollback nie zmieniają członkostwa, przypisań ról
  ani outboxa. Sukces usuwa członkostwo i zapisuje jeden wpis odświeżenia dla gildii.
- **Po commit:** sprawdzić, że lokalny cache i SignalR są aktualizowane raz po
  sukcesie, nigdy po odmowie lub nieudanym zatwierdzeniu.
- **Regresja HTTP i ról:** odmowa nadal daje 404, sukces 204; właściciel nie może
  opuścić gildii. Ponownie sprawdzić tworzenie, przesuwanie i usuwanie ról,
  w tym ochronę `everyone` i ograniczenia zmiany własnych ról.

Osobno dla guardów hierarchii: sprawdzić, że handler zapisuje encje przekazane
przez `IExecutionContext.Data` bez ponownego odczytu. Błąd walidacji po zgodzie
guarda i anulowanie przed zapisem mają zwolnić blokadę bez wpisu do outboxa.
Ponowne przypisanie tej samej roli i samo przesunięcie roli nie dodają wpisu.

## Dołączanie przez zaproszenie

- Dwie różne osoby akceptują kod z ostatnim wolnym użyciem: jedno nowe członkostwo,
  jeden przyrost `Uses`, jeden wpis do outboxa i jedno powiadomienie. Druga osoba
  otrzymuje odmowę. Dla `MaxUses = null` obie mogą dołączyć.
- Dwa równoczesne żądania tego samego użytkownika zwracają gildię. Ponowienie
  po wyczerpaniu limitu nadal zwraca gildię obecnemu członkowi, jeśli kod nie
  wygasł. Nie zwiększa licznika i nie powtarza aktualizacji cache ani SignalR.
- Kod wygasający podczas oczekiwania na blokadę nie tworzy członkostwa. Błąd
  zapisu po zwiększeniu `Uses` wycofuje licznik, członkostwo i outbox. Błąd
  notyfikacji po commit nie wycofuje żadnego z tych zapisów.
- **Osobny etap: `AllowOnInvite`.** Rejestracja anonimowa sprawdza kod przed
  utworzeniem konta, a wynik późniejszej próby dołączenia jest ignorowany.
  Atomowość dołączenia nie gwarantuje atomowości rejestracji. Docelowy test:
  dwie rejestracje na ostatnie użycie, tylko jedna tworzy konto i dostaje token.
