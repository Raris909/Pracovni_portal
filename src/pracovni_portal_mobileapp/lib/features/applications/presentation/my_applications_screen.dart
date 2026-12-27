import 'package:flutter/material.dart';
import '../../../shared/widgets/page_controls.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/theme/status_colors.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/application_repository.dart';
import '../domain/application_model.dart';
import '../../notifications/presentation/notifications_screen.dart';

Color statusColor(BuildContext context, ApplicationStatus s) => switch (s) {
      ApplicationStatus.accepted => context.statusColors.success,
      ApplicationStatus.rejected => Theme.of(context).colorScheme.error,
      ApplicationStatus.inProgress => Theme.of(context).colorScheme.primary,
      ApplicationStatus.withdrawn => Theme.of(context).colorScheme.outline,
      ApplicationStatus.submitted => context.statusColors.warning,
    };

class StatusChip extends StatelessWidget {
  const StatusChip(this.status, {super.key});

  final ApplicationStatus status;

  @override
  Widget build(BuildContext context) {
    final color = statusColor(context, status);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
      decoration: BoxDecoration(
        color: color.withValues(alpha: 0.12),
        borderRadius: BorderRadius.circular(20),
      ),
      child: Text(status.label,
          style: TextStyle(color: color, fontWeight: FontWeight.w600, fontSize: 12)),
    );
  }
}

class MyApplicationsScreen extends ConsumerStatefulWidget {
  const MyApplicationsScreen({super.key});

  @override
  ConsumerState<MyApplicationsScreen> createState() => _MyApplicationsScreenState();
}

class _MyApplicationsScreenState extends ConsumerState<MyApplicationsScreen> {
  ApplicationStatus? _filter;
  int _offset = 0;

  @override
  Widget build(BuildContext context) {
    final provider = myApplicationsProvider((_offset, _filter));
    final applications = ref.watch(provider);
    return Scaffold(
      appBar: AppBar(title: const Text('Moje přihlášky'),
      actions: const [NotificationBell()],),
      body: Column(
        children: [
          SizedBox(
            height: 52,
            child: ListView(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
              children: [
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: FilterChip(
                    label: const Text('Všechny'),
                    selected: _filter == null,
                    onSelected: (_) => setState(() { _offset = 0; _filter = null; }),
                  ),
                ),
                for (final s in ApplicationStatus.values)
                  Padding(
                    padding: const EdgeInsets.only(right: 8),
                    child: FilterChip(
                      label: Text(s.label),
                      selected: _filter == s,
                      onSelected: (_) => setState(() { _offset = 0; _filter = s; }),
                    ),
                  ),
              ],
            ),
          ),
          Expanded(
            child: applications.when(
              loading: () => const Center(child: CircularProgressIndicator()),
              error: (e, _) =>
                  ErrorView(error: e, onRetry: () => ref.invalidate(myApplicationsProvider)),
              data: (page) {
                final list = page.items;
                return RefreshIndicator(
                  onRefresh: () async {
                    ref.invalidate(myApplicationsProvider);
                    await ref.read(provider.future);
                  },
                  child: list.isEmpty
                      ? ListView(children: [
                          SizedBox(
                            height: 320,
                            child: EmptyView(
                              icon: Icons.assignment_outlined,
                              title: _filter == null ? 'Zatím nemáte žádné přihlášky' : 'Žádné přihlášky v tomto stavu',
                              message: _filter == null
                                  ? 'Najděte zajímavou pozici v záložce Nabídky.'
                                  : null,
                            ),
                          ),
                        ])
                      : ListView.separated(
                          physics: const AlwaysScrollableScrollPhysics(),
                          padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
                          itemCount: list.length,
                          separatorBuilder: (_, __) => const SizedBox(height: 8),
                          itemBuilder: (context, i) => _ApplicationCard(application: list[i]),
                        ),
                );
              },
            ),
          ),
          if (applications.valueOrNull case final page?)
            PageControls(offset: _offset, hasNext: page.hasNext,
                onChanged: (value) => setState(() => _offset = value)),
        ],
      ),
    );
  }
}

class _ApplicationCard extends StatelessWidget {
  const _ApplicationCard({required this.application});

  final ApplicationSummary application;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final a = application;
    return Card(
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: () => context.go('/applications/${a.id}'),
        child: DecoratedBox(
          decoration: BoxDecoration(
            border: Border(left: BorderSide(color: statusColor(context, a.status), width: 5)),
          ),
          child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(a.jobTitle,
                        style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w600)),
                  ),
                  StatusChip(a.status),
                ],
              ),
              const SizedBox(height: 2),
              Text(a.companyName),
              const SizedBox(height: 8),
              if (a.currentStageName != null && !a.status.isClosed)
                Row(children: [
                  Icon(Icons.flag_outlined, size: 16, color: theme.colorScheme.primary),
                  const SizedBox(width: 4),
                  Expanded(
                    child: Text(
                      'Aktuální kolo: ${a.currentStageName}'
                      '${a.currentStageStatus == null ? '' : ' (${a.currentStageStatus!.label})'}',
                      style: theme.textTheme.bodySmall,
                    ),
                  ),
                ]),
              const SizedBox(height: 4),
              Text('Odesláno ${formatDate(a.submittedAt)}', style: theme.textTheme.bodySmall),
            ],
          ),
        ),
        ),
      ),
    );
  }
}
