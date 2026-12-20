class AppConfig {
  const AppConfig._();

  static const String apiBaseUrl = String.fromEnvironment(
    'API_BASE_URL',
    defaultValue: 'http://10.0.2.2:5080',
  );

  static const String chatHubUrl = '$apiBaseUrl/hubs/chat';
  static const String notificationHubUrl = '$apiBaseUrl/hubs/notifications';

  /// Page size used for `GET /api/jobs` (backend allows 1–100).
  static const int jobsPageSize = 20;
}
