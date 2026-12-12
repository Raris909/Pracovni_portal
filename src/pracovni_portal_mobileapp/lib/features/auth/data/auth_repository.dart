import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../domain/user_model.dart';

class AuthRepository {
  AuthRepository(this._dio);

  final Dio _dio;

  /// `POST /api/auth/login`
  Future<AuthSession> login({required String email, required String password}) {
    return apiCall(() async {
      final response = await _dio.post<Map<String, dynamic>>(
        '/api/auth/login',
        data: {'email': email.trim(), 'password': password},
      );
      return AuthSession.fromJson(response.data!);
    });
  }

  /// `POST /api/auth/register` – the mobile app registers candidates only.
  Future<AuthSession> registerCandidate({
    required String firstName,
    required String lastName,
    required String email,
    required String password,
    required String confirmPassword,
  }) {
    return apiCall(() async {
      final response = await _dio.post<Map<String, dynamic>>(
        '/api/auth/register',
        data: {
          'firstName': firstName.trim(),
          'lastName': lastName.trim(),
          'email': email.trim(),
          'password': password,
          'confirmPassword': confirmPassword,
          'role': 'candidate',
        },
      );
      return AuthSession.fromJson(response.data!);
    });
  }

  /// `POST /api/auth/logout` – revokes the access token on the server and closes its chat connections.
  Future<void> logout() => apiCall(() => _dio.post('/api/auth/logout'));
}

final authRepositoryProvider =
    Provider<AuthRepository>((ref) => AuthRepository(ref.watch(dioProvider)));
