/// Build-time configuration.
///
/// Override the API address with `--dart-define=API_BASE_URL=https://example.com`.
/// Defaults: `10.0.2.2` is the host machine as seen from the Android emulator
/// (the API listens on port 5080, see `docs/development.md`).
class AppConfig {
  const AppConfig._();

  static const String apiBaseUrl = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://10.0.2.2:5080',
  );

  static const String chatHubUrl = '$apiBaseUrl/hubs/chat';

  /// Page size used for `GET /api/jobs` (backend allows 1–100).
  static const int jobsPageSize = 20;
}
