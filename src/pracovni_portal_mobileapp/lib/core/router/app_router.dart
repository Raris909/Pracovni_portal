import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../features/applications/presentation/application_detail_screen.dart';
import '../../features/applications/presentation/my_applications_screen.dart';
import '../../features/auth/presentation/account_screen.dart';
import '../../features/auth/presentation/auth_controller.dart';
import '../../features/auth/presentation/login_screen.dart';
import '../../features/auth/presentation/register_screen.dart';
import '../../features/chat/presentation/chat_room_screen.dart';
import '../../features/chat/presentation/conversations_screen.dart';
import '../../features/jobs/presentation/job_detail_screen.dart';
import '../../features/jobs/presentation/jobs_feed_screen.dart';
import '../../features/notifications/presentation/notifications_screen.dart';
import '../../features/profile/presentation/cv_ai_review_screen.dart';
import '../../features/profile/presentation/cv_manager_screen.dart';
import '../../features/profile/presentation/profile_edit_screen.dart';
import '../../features/profile/presentation/profile_screen.dart';
import '../../shared/widgets/main_scaffold.dart';

final _rootNavigatorKey = GlobalKey<NavigatorState>();

const _authRoutes = {'/login', '/register'};

final appRouterProvider = Provider<GoRouter>((ref) {
  // Re-evaluate `redirect` whenever the session changes (login, logout, expiry).
  final authChanges = ValueNotifier<int>(0);
  ref.listen(authControllerProvider, (_, __) => authChanges.value++);
  ref.onDispose(authChanges.dispose);

  return GoRouter(
    navigatorKey: _rootNavigatorKey,
    initialLocation: '/splash',
    refreshListenable: authChanges,
    redirect: (context, state) {
      final status = ref.read(authControllerProvider).status;
      final location = state.matchedLocation;
      switch (status) {
        case AuthStatus.unknown:
          return location == '/splash' ? null : '/splash';
        case AuthStatus.unauthenticated:
          return _authRoutes.contains(location) ? null : '/login';
        case AuthStatus.authenticated:
          return (_authRoutes.contains(location) || location == '/splash') ? '/jobs' : null;
      }
    },
    routes: [
      GoRoute(
        path: '/splash',
        builder: (context, state) => const _SplashScreen(),
      ),
      GoRoute(path: '/login', builder: (context, state) => const LoginScreen()),
      GoRoute(path: '/register', builder: (context, state) => const RegisterScreen()),
      GoRoute(path: '/notifications', builder: (context, state) => const NotificationsScreen()),
      // Full-screen chat room above the tab bar.
      GoRoute(
        path: '/conversations/:id',
        parentNavigatorKey: _rootNavigatorKey,
        builder: (context, state) =>
            ChatRoomScreen(conversationId: state.pathParameters['id']!),
      ),
      GoRoute(
        path: '/notifications/applications/:id',
        parentNavigatorKey: _rootNavigatorKey,
        builder: (context, state) =>
            ApplicationDetailScreen(applicationId: state.pathParameters['id']!),
      ),
      StatefulShellRoute.indexedStack(
        builder: (context, state, navigationShell) =>
            MainScaffold(navigationShell: navigationShell),
        branches: [
          StatefulShellBranch(routes: [
            GoRoute(
              path: '/jobs',
              builder: (context, state) => const JobsFeedScreen(),
              routes: [
                GoRoute(
                  path: ':id',
                  builder: (context, state) =>
                      JobDetailScreen(jobId: state.pathParameters['id']!),
                ),
              ],
            ),
          ]),
          StatefulShellBranch(routes: [
            GoRoute(
              path: '/applications',
              builder: (context, state) => const MyApplicationsScreen(),
              routes: [
                GoRoute(
                  path: ':id',
                  builder: (context, state) =>
                      ApplicationDetailScreen(applicationId: state.pathParameters['id']!),
                ),
              ],
            ),
          ]),
          StatefulShellBranch(routes: [
            GoRoute(path: '/chat', builder: (context, state) => const ConversationsScreen()),
          ]),
          StatefulShellBranch(routes: [
            GoRoute(
              path: '/profile',
              builder: (context, state) => const ProfileScreen(),
              routes: [
                GoRoute(
                  path: 'edit',
                  builder: (context, state) => const ProfileEditScreen(),
                ),
                GoRoute(
                  path: 'account',
                  builder: (context, state) => const AccountScreen(),
                ),
                GoRoute(
                  path: 'cv',
                  builder: (context, state) => const CvManagerScreen(),
                ),
                GoRoute(
                  path: 'cv-review',
                  builder: (context, state) => CvAiReviewScreen(
                    documentId: state.uri.queryParameters['documentId'],
                  ),
                ),
              ],
            ),
          ]),
        ],
      ),
    ],
  );
});

class _SplashScreen extends StatelessWidget {
  const _SplashScreen();

  @override
  Widget build(BuildContext context) {
    final scheme = Theme.of(context).colorScheme;
    return Scaffold(
      body: Center(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Container(
              width: 84,
              height: 84,
              decoration: BoxDecoration(
                color: scheme.primaryContainer,
                borderRadius: BorderRadius.circular(26),
              ),
              child: Icon(Icons.work_rounded, size: 44, color: scheme.onPrimaryContainer),
            ),
            const SizedBox(height: 24),
            const SizedBox(width: 28, height: 28, child: CircularProgressIndicator(strokeWidth: 3)),
          ],
        ),
      ),
    );
  }
}
