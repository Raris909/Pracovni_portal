import 'dart:convert';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import '../../features/auth/domain/user_model.dart';

/// Persists the JWT session in the platform keystore (Keychain / EncryptedSharedPreferences).
class TokenStorage {
  TokenStorage([FlutterSecureStorage? storage])
      : _storage = storage ??
            const FlutterSecureStorage(
              // Keep the token on this device only (not synced to iCloud Keychain or restored on another phone).
              iOptions: IOSOptions(accessibility: KeychainAccessibility.unlocked_this_device),
            );

  static const _key = 'auth_session';
  final FlutterSecureStorage _storage;

  Future<AuthSession?> read() async {
    try {
      final raw = await _storage.read(key: _key);
      if (raw == null) return null;
      return AuthSession.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } catch (_) {
      // Corrupted or unreadable entry – treat as signed out.
      await clear();
      return null;
    }
  }

  Future<void> write(AuthSession session) =>
      _storage.write(key: _key, value: jsonEncode(session.toJson()));

  Future<void> clear() async {
    try {
      await _storage.delete(key: _key);
    } catch (_) {}
  }
}

final tokenStorageProvider = Provider<TokenStorage>((ref) => TokenStorage());
