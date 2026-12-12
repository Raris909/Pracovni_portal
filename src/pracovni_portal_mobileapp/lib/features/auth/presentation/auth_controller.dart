import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../../../core/storage/token_storage.dart';
import '../data/auth_repository.dart';
import '../domain/user_model.dart';

enum AuthStatus { unknown, authenticated, unauthenticated }

class AuthState {
  const AuthState._(this.status, this.session);

  const AuthState.unknown() : this._(AuthStatus.unknown, null);
  const AuthState.unauthenticated() : this._(AuthStatus.unauthenticated, null);
  const AuthState.authenticated(AuthSession session)
      : this._(AuthStatus.authenticated, session);

  final AuthStatus status;
  final AuthSession? session;

  AppUser? get user => session?.user;
}

/// Owns the signed-in session (JWT + user) and keeps it in secure storage.
class AuthController extends Notifier<AuthState> {
  @override
  AuthState build() {
    Future.microtask(_restore);
    return const AuthState.unknown();
  }

  TokenStorage get _storage => ref.read(tokenStorageProvider);

  Future<void> _restore() async {
    final session = await _storage.read();
    if (session == null || session.isExpired || !session.user.isCandidate) {
      await _storage.clear();
      state = const AuthState.unauthenticated();
      return;
    }
    state = AuthState.authenticated(session);
  }

  Future<void> login(String email, String password) async {
    final session = await ref
        .read(authRepositoryProvider)
        .login(email: email, password: password);
    await _accept(session);
  }

  Future<void> register({
    required String firstName,
    required String lastName,
    required String email,
    required String password,
    required String confirmPassword,
  }) async {
    final session = await ref.read(authRepositoryProvider).registerCandidate(
          firstName: firstName,
          lastName: lastName,
          email: email,
          password: password,
          confirmPassword: confirmPassword,
        );
    await _accept(session);
  }

  Future<void> _accept(AuthSession session) async {
    // Company accounts belong to the web app (assignment: HR side is web only).
    if (!session.user.isCandidate) {
      throw const ApiException(
          'Mobilní aplikace je určena pouze uchazečům. Firemní účet použijte ve webové aplikaci.');
    }
    await _storage.write(session);
    state = AuthState.authenticated(session);
  }

  /// User-initiated sign-out: revoke the token on the server first (best effort), then forget it.
  Future<void> logout() async {
    try {
      await ref.read(authRepositoryProvider).logout().timeout(const Duration(seconds: 5));
    } catch (_) {
      // Offline or already expired – the local sign-out must succeed regardless.
    }
    await _clearSession();
  }

  Future<void> _clearSession() async {
    await _storage.clear();
    state = const AuthState.unauthenticated();
  }

  /// Called by the HTTP layer when the API rejects the stored token (JWT lifetime is 30 min).
  /// The token is already invalid on the server, so only the local session is cleared.
  void sessionExpired() {
    if (state.status == AuthStatus.authenticated) {
      _clearSession();
    }
  }
}

final authControllerProvider =
    NotifierProvider<AuthController, AuthState>(AuthController.new);
