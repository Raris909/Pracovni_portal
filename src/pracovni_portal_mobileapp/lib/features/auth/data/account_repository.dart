import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';

/// Account management (`/api/account`).
class AccountRepository {
  AccountRepository(this._dio);

  final Dio _dio;

  /// `PUT /api/account/password` – wrong current password returns `400`.
  Future<void> changePassword({required String currentPassword, required String newPassword}) =>
      apiCall(() => _dio.put('/api/account/password',
          data: {'currentPassword': currentPassword, 'newPassword': newPassword}));

  /// `POST /api/account/deactivate` – the account can no longer sign in afterwards.
  Future<void> deactivate({required String currentPassword}) => apiCall(
      () => _dio.post('/api/account/deactivate', data: {'currentPassword': currentPassword}));
}

final accountRepositoryProvider =
    Provider<AccountRepository>((ref) => AccountRepository(ref.watch(dioProvider)));
