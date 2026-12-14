import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../features/auth/presentation/auth_controller.dart';
import '../config/app_config.dart';
import '../storage/token_storage.dart';
import 'dart:ui';

/// Error with a user-presentable (Czech) message.
class ApiException implements Exception {
  const ApiException(this.message, {this.statusCode});

  final String message;
  final int? statusCode;

  bool get isNotFound => statusCode == 404;
  bool get isConflict => statusCode == 409;

  @override
  String toString() => message;
}

/// Runs [call] and converts transport/HTTP failures into [ApiException].
Future<T> apiCall<T>(Future<T> Function() call) async {
  try {
    return await call();
  } on DioException catch (e) {
    throw _toApiException(e);
  }
}

ApiException _toApiException(DioException e) {
  switch (e.type) {
    case DioExceptionType.connectionTimeout:
    case DioExceptionType.sendTimeout:
    case DioExceptionType.receiveTimeout:
      return const ApiException('Server neodpovídá. Zkuste to prosím znovu.');
    case DioExceptionType.connectionError:
      return const ApiException(
          'Nelze se připojit k serveru. Zkontrolujte připojení k internetu.');
    default:
      break;
  }

  final status = e.response?.statusCode;
  final message = _messageFromBody(e.response?.data);
  if (message != null) return ApiException(message, statusCode: status);

  switch (status) {
    case 401:
      return const ApiException('Přihlášení vypršelo. Přihlaste se prosím znovu.',
          statusCode: 401);
    case 403:
      return const ApiException('K této akci nemáte oprávnění.', statusCode: 403);
    case 429:
      return const ApiException('Příliš mnoho pokusů. Zkuste to prosím za minutu.', statusCode: 429);
    case 404:
      return const ApiException('Požadovaná položka nebyla nalezena.',
          statusCode: 404);
    case 409:
      return const ApiException('Akci nelze provést v aktuálním stavu.',
          statusCode: 409);
    default:
      return ApiException('Neočekávaná chyba serveru${status != null ? ' ($status)' : ''}.',
          statusCode: status);
  }
}

/// Understands both ProblemDetails (`title`, `detail`, `errors`) and `{ "message": ... }`.
String? _messageFromBody(Object? data) {
  if (data is! Map) return null;
  final errors = data['errors'];
  if (errors is Map && errors.isNotEmpty) {
    final messages = errors.values
        .expand((v) => v is List ? v : [v])
        .map((v) => v.toString())
        .toList();
    if (messages.isNotEmpty) return messages.join('\n');
  }
  for (final key in ['message', 'detail', 'title']) {
    final value = data[key];
    if (value is String && value.trim().isNotEmpty) return value;
  }
  return null;
}

String errorText(Object error) =>
    error is ApiException ? error.message : 'Něco se nepovedlo. Zkuste to prosím znovu.';

final dioProvider = Provider<Dio>((ref) {
  final dio = Dio(BaseOptions(
    baseUrl: AppConfig.apiBaseUrl,
    connectTimeout: const Duration(seconds: 15),
    receiveTimeout: const Duration(seconds: 30),
    sendTimeout: const Duration(seconds: 30),
    headers: {
      'Accept': 'application/json',
      'Accept-Language': 'cs-CZ',
    },
  ));

  dio.interceptors.add(InterceptorsWrapper(
    onRequest: (options, handler) async {
      final localeTag = PlatformDispatcher.instance.locale.toLanguageTag();
      options.headers['Accept-Language'] =
          localeTag.isNotEmpty ? localeTag : 'cs-CZ';

      final session = await ref.read(tokenStorageProvider).read();
      if (session != null) {
        options.headers['Authorization'] = 'Bearer ${session.accessToken}';
      }
      handler.next(options);
    },
    onError: (error, handler) {
      // An expired/invalid token on an authenticated call ends the session.
      if (error.response?.statusCode == 401 &&
          error.requestOptions.headers.containsKey('Authorization')) {
        ref.read(authControllerProvider.notifier).sessionExpired();
      }
      handler.next(error);
    },
  ));

  return dio;
});
