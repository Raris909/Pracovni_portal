import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/theme/status_colors.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/application_repository.dart';
import '../domain/application_model.dart';
import 'interview_booking_sheet.dart';
import 'my_applications_screen.dart';

class ApplicationDetailScreen extends ConsumerWidget {
  const ApplicationDetailScreen({super.key, required this.applicationId});

  final String applicationId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final detail = ref.watch(applicationDetailProvider(applicationId));
    return Scaffold(
      appBar: AppBar(title: const Text('Přihláška')),
      body: detail.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(
            error: e, onRetry: () => ref.invalidate(applicationDetailProvider(applicationId))),
        data: (a) => RefreshIndicator(
          onRefresh: () async {
            ref.invalidate(applicationDetailProvider(applicationId));
            await ref.read(applicationDetailProvider(applicationId).future);
          },
          child: ListView(
            padding: const EdgeInsets.all(16),
            children: [
              Text(a.jobTitle, style: Theme.of(context).textTheme.headlineSmall),
              const SizedBox(height: 4),
              Text([a.companyName, if (a.location != null) a.location!].join(' • ')),
              const SizedBox(height: 12),
              Row(children: [
                StatusChip(a.status),
                const SizedBox(width: 12),
                Text('Odesláno ${formatDate(a.submittedAt)}',
                    style: Theme.of(context).textTheme.bodySmall),
              ]),
              if (a.conversationId != null) ...[
                const SizedBox(height: 16),
                OutlinedButton.icon(
                  icon: const Icon(Icons.chat_bubble_outline),
                  label: const Text('Chat s HR'),
                  onPressed: () => context.push('/conversations/${a.conversationId}'),
                ),
              ],
              const SectionHeader('Průběh přijímacího řízení'),
              if (a.stages.isEmpty)
                const Text('Firma zatím nedefinovala jednotlivá kola.')
              else
                for (var i = 0; i < a.stages.length; i++)
                  _StageTile(
                    application: a,
                    stage: a.stages[i],
                    isLast: i == a.stages.length - 1,
                  ),
              if (a.coverMessage != null && a.coverMessage!.isNotEmpty) ...[
                const SectionHeader('Průvodní zpráva'),
                Text(a.coverMessage!),
              ],
              if (a.documents.isNotEmpty) ...[
                const SectionHeader('Přiložené dokumenty'),
                for (final d in a.documents)
                  ListTile(
                    contentPadding: EdgeInsets.zero,
                    leading: const Icon(Icons.attach_file),
                    title: Text(d.originalFilename),
                    subtitle: Text(formatFileSize(d.sizeBytes)),
                  ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _StageTile extends StatelessWidget {
  const _StageTile({required this.application, required this.stage, required this.isLast});

  final ApplicationDetail application;
  final ApplicationStage stage;
  final bool isLast;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final (icon, color) = switch (stage.status) {
      StageStatus.passed => (Icons.check_circle, context.statusColors.success),
      StageStatus.failed => (Icons.cancel, theme.colorScheme.error),
      StageStatus.skipped => (Icons.skip_next, theme.colorScheme.outline),
      StageStatus.inProgress => (Icons.play_circle, theme.colorScheme.primary),
      StageStatus.pending => (Icons.radio_button_unchecked, theme.colorScheme.outline),
    };
    final canBook = stage.isInterview && stage.isOpen && !application.status.isClosed;

    return IntrinsicHeight(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Column(
            children: [
              Icon(icon, color: color),
              if (!isLast) Expanded(child: Container(width: 2, color: theme.colorScheme.outlineVariant)),
            ],
          ),
          const SizedBox(width: 12),
          Expanded(
            child: Padding(
              padding: const EdgeInsets.only(bottom: 16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('${stage.position}. ${stage.name}',
                      style: theme.textTheme.titleSmall?.copyWith(fontWeight: FontWeight.w600)),
                  Text('${stageKindLabel(stage.kind)} • ${stage.status.label}',
                      style: theme.textTheme.bodySmall?.copyWith(color: color)),
                  if (stage.description != null && stage.description!.isNotEmpty)
                    Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Text(stage.description!, style: theme.textTheme.bodySmall),
                    ),
                  if (canBook)
                    Padding(
                      padding: const EdgeInsets.only(top: 8),
                      child: FilledButton.tonalIcon(
                        icon: const Icon(Icons.event_available),
                        label: const Text('Termín pohovoru'),
                        onPressed: () =>
                            showInterviewBookingSheet(context, application.id, stage),
                      ),
                    ),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
