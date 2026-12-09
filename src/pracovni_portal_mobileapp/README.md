# Pracovní portál – mobilní aplikace (Flutter)

Klient pro **uchazeče o zaměstnání**. Část pro firmy/HR je pouze ve webové aplikaci;
firemní účet se v mobilní aplikaci nepřihlásí.

Dokumentace: [docs/mobile.md](../../docs/mobile.md).

## Spuštění

```bash
cd src/pracovni_portal_mobileapp
flutter pub get
flutter run                                   # Android emulátor -> http://10.0.2.2:5080
flutter run --dart-define=API_BASE_URL=http://localhost:5080        # iOS simulátor
flutter run --dart-define=API_BASE_URL=http://<IP-počítače>:5080    # fyzické zařízení
flutter analyze && flutter test
```

Backend musí běžet (viz [docs/development.md](../../docs/development.md)).
Pro fyzické zařízení musí API naslouchat na síťovém rozhraní (např. `--urls http://0.0.0.0:5080`).
Produkční build používá `--dart-define=API_BASE_URL=https://...`.
