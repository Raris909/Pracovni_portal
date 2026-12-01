import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pracovni_portal_mobileapp/core/network/api_client.dart';
import 'package:pracovni_portal_mobileapp/core/storage/token_storage.dart';
import 'package:pracovni_portal_mobileapp/features/auth/data/auth_repository.dart';
import 'package:pracovni_portal_mobileapp/features/auth/domain/user_model.dart';
import 'package:pracovni_portal_mobileapp/features/auth/presentation/auth_controller.dart';
import 'package:pracovni_portal_mobileapp/features/auth/presentation/login_screen.dart';

class _MemoryStorage extends TokenStorage {
  AuthSession? stored;

  @override
  Future<AuthSession?> read() async => stored;

  @override
  Future<void> write(AuthSession session) async => stored = session;

  @override
  Future<void> clear() async => stored = null;
}

class _FakeAuthRepository implements AuthRepository {
  _FakeAuthRepository(this.role);

  final String role;

  AuthSession get _session => AuthSession(
        accessToken: 'jwt',
        expiresAt: DateTime.now().add(const Duration(minutes: 30)),
        user: AppUser(
            id: 'u1', email: 'a@b.cz', firstName: 'Jan', lastName: 'Novák', role: role),
      );

  @override
  Future<AuthSession> login({required String email, required String password}) async => _session;

  @override
  Future<AuthSession> registerCandidate({
    required String firstName,
    required String lastName,
    required String email,
    required String password,
    required String confirmPassword,
  }) async =>
      _session;
}

ProviderContainer _container(_MemoryStorage storage, String role) {
  final container = ProviderContainer(overrides: [
    tokenStorageProvider.overrideWithValue(storage),
    authRepositoryProvider.overrideWithValue(_FakeAuthRepository(role)),
  ]);
  addTearDown(container.dispose);
  return container;
}

void main() {
  test('candidate login stores the session', () async {
    final storage = _MemoryStorage();
    final container = _container(storage, 'candidate');
    final controller = container.read(authControllerProvider.notifier);
    await Future<void>.delayed(Duration.zero); // let session restore finish
    expect(container.read(authControllerProvider).status, AuthStatus.unauthenticated);

    await controller.login('a@b.cz', 'heslo');

    expect(container.read(authControllerProvider).status, AuthStatus.authenticated);
    expect(storage.stored?.accessToken, 'jwt');
  });

  test('company accounts are rejected in the mobile app', () async {
    final storage = _MemoryStorage();
    final container = _container(storage, 'company');
    final controller = container.read(authControllerProvider.notifier);
    await Future<void>.delayed(Duration.zero);

    await expectLater(controller.login('a@b.cz', 'heslo'), throwsA(isA<ApiException>()));

    expect(container.read(authControllerProvider).status, AuthStatus.unauthenticated);
    expect(storage.stored, isNull);
  });

  test('stored valid session is restored on start, logout clears it', () async {
    final storage = _MemoryStorage()
      ..stored = AuthSession(
        accessToken: 'jwt',
        expiresAt: DateTime.now().add(const Duration(minutes: 10)),
        user: const AppUser(
            id: 'u1', email: 'a@b.cz', firstName: 'Jan', lastName: 'Novák', role: 'candidate'),
      );
    final container = _container(storage, 'candidate');
    final controller = container.read(authControllerProvider.notifier);
    await Future<void>.delayed(Duration.zero);
    expect(container.read(authControllerProvider).status, AuthStatus.authenticated);

    await controller.logout();
    expect(container.read(authControllerProvider).status, AuthStatus.unauthenticated);
    expect(storage.stored, isNull);
  });

  testWidgets('login form validates empty input', (tester) async {
    await tester.pumpWidget(ProviderScope(
      overrides: [tokenStorageProvider.overrideWithValue(_MemoryStorage())],
      child: const MaterialApp(home: LoginScreen()),
    ));

    await tester.tap(find.widgetWithText(FilledButton, 'Přihlásit se'));
    await tester.pump();

    expect(find.text('E-mail je povinný.'), findsOneWidget);
    expect(find.text('Heslo je povinné.'), findsOneWidget);
  });
}
