import 'package:flutter/material.dart';
import '../../../shared/widgets/page_controls.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../core/network/api_client.dart';
import '../../../core/theme/status_colors.dart';
import '../../../core/utils/formatters.dart';
import '../../../shared/widgets/state_views.dart';
import '../data/profile_repository.dart';
import '../domain/cv_review_model.dart';

/// AI evaluation of the candidate's CV (`/api/profiles/me/cv-reviews`).
class CvAiReviewScreen extends ConsumerStatefulWidget {
  const CvAiReviewScreen({super.key, this.documentId});

  /// CV to analyse; `null` = the current CV from the profile.
  final String? documentId;

  @override
  ConsumerState<CvAiReviewScreen> createState() => _CvAiReviewScreenState();
}

class _CvAiReviewScreenState extends ConsumerState<CvAiReviewScreen> {
  int _offset = 0;
  String? _selectedId;
  bool _running = false;

  Future<void> _runAnalysis() async {
    setState(() => _running = true);
    try {
      final review = await ref.read(profileRepositoryProvider).createReview(
            documentId: widget.documentId,
          );
      ref.invalidate(cvReviewsProvider);
      if (!mounted) return;
      setState(() { _offset = 0; _selectedId = review.id; });
      if (review.status == CvReviewStatus.failed) {
        showSnack(context, review.errorMessage ?? 'Analýza CV se nezdařila.', error: true);
      }
    } catch (e) {
      if (mounted) showSnack(context, errorText(e), error: true);
    } finally {
      if (mounted) setState(() => _running = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final reviews = ref.watch(cvReviewsProvider(_offset));
    final hasCv = ref.watch(profileProvider).valueOrNull?.currentCvId != null;

    return Scaffold(
      appBar: AppBar(title: const Text('AI analýza CV')),
      body: reviews.when(
        loading: () => const Center(child: CircularProgressIndicator()),
        error: (e, _) => ErrorView(error: e, onRetry: () => ref.invalidate(cvReviewsProvider)),
        data: (page) {
          final list = page.items;
          final selectedId = _selectedId ?? (list.isNotEmpty ? list.first.id : null);
          return ListView(
            padding: const EdgeInsets.all(16),
            children: [
              FilledButton.icon(
                icon: _running
                    ? const SizedBox(
                        width: 18, height: 18, child: CircularProgressIndicator(strokeWidth: 2))
                    : const Icon(Icons.auto_awesome),
                label: Text(_running ? 'AI analyzuje CV…' : 'Spustit novou AI analýzu'),
                onPressed: (_running || (!hasCv && widget.documentId == null)) ? null : _runAnalysis,
              ),
              if (!hasCv && widget.documentId == null) ...[
                const SizedBox(height: 8),
                Text('Nejprve nahrajte CV v sekci Moje CV.',
                    style: TextStyle(color: Theme.of(context).colorScheme.error)),
                TextButton(
                    onPressed: () => context.push('/profile/cv'),
                    child: const Text('Přejít na Moje CV')),
              ],
              if (_running)
                const Padding(
                  padding: EdgeInsets.only(top: 8),
                  child: Text('Analýza může trvat až minutu, nezavírejte prosím aplikaci.'),
                ),
              const SizedBox(height: 16),
              if (selectedId == null)
                const SizedBox(
                  height: 280,
                  child: EmptyView(
                    icon: Icons.insights_outlined,
                    title: 'Zatím žádné hodnocení',
                    message:
                        'Spusťte analýzu a získáte zpětnou vazbu a doporučení ke zlepšení životopisu.',
                  ),
                )
              else
                _ReviewDetail(reviewId: selectedId),
              if (list.length > 1) ...[
                const SectionHeader('Historie hodnocení'),
                for (final r in list)
                  Card(
                    color: r.id == selectedId
                        ? Theme.of(context).colorScheme.secondaryContainer
                        : null,
                    child: ListTile(
                      leading: _ScoreBadge(score: r.score, status: r.status),
                      title: Text(formatDateTime(r.createdAt)),
                      subtitle: Text(_statusLabel(r.status)),
                      onTap: () => setState(() => _selectedId = r.id),
                    ),
                  ),
              ],
              PageControls(offset: _offset, hasNext: page.hasNext,
                  onChanged: (value) => setState(() {
                    _offset = value;
                    _selectedId = null;
                  })),
            ],
          );
        },
      ),
    );
  }
}

String _statusLabel(CvReviewStatus s) => switch (s) {
      CvReviewStatus.queued => 'Ve frontě',
      CvReviewStatus.processing => 'Zpracovává se',
      CvReviewStatus.succeeded => 'Dokončeno',
      CvReviewStatus.failed => 'Selhalo',
    };

Color _scoreColor(BuildContext context, int score) {
  final colors = context.statusColors;
  return score >= 75
      ? colors.success
      : (score >= 50 ? colors.warning : Theme.of(context).colorScheme.error);
}

class _ScoreBadge extends StatelessWidget {
  const _ScoreBadge({required this.score, required this.status});

  final int? score;
  final CvReviewStatus status;

  @override
  Widget build(BuildContext context) {
    if (score == null) {
      return CircleAvatar(
        backgroundColor: Theme.of(context).colorScheme.errorContainer,
        child: Icon(status == CvReviewStatus.failed ? Icons.error_outline : Icons.hourglass_empty),
      );
    }
    return CircleAvatar(
      backgroundColor: _scoreColor(context, score!).withValues(alpha: 0.15),
      child: Text('$score',
          style: TextStyle(color: _scoreColor(context, score!), fontWeight: FontWeight.bold)),
    );
  }
}

class _ReviewDetail extends ConsumerWidget {
  const _ReviewDetail({required this.reviewId});

  final String reviewId;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final review = ref.watch(cvReviewDetailProvider(reviewId));
    return review.when(
      loading: () => const Padding(
          padding: EdgeInsets.all(32), child: Center(child: CircularProgressIndicator())),
      error: (e, _) =>
          ErrorView(error: e, onRetry: () => ref.invalidate(cvReviewDetailProvider(reviewId))),
      data: (r) {
        final theme = Theme.of(context);
        final result = r.result;
        return Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Card(
              child: Padding(
                padding: const EdgeInsets.all(20),
                child: Column(
                  children: [
                    Text('Celkové skóre CV', style: theme.textTheme.titleMedium),
                    const SizedBox(height: 12),
                    if (r.score != null) ...[
                      Text('${r.score} / 100',
                          style: theme.textTheme.displayMedium?.copyWith(
                              color: _scoreColor(context, r.score!), fontWeight: FontWeight.bold)),
                      const SizedBox(height: 8),
                      LinearProgressIndicator(
                        value: r.score! / 100,
                        color: _scoreColor(context, r.score!),
                        minHeight: 8,
                        borderRadius: BorderRadius.circular(4),
                      ),
                    ] else
                      Text(_statusLabel(r.status), style: theme.textTheme.headlineSmall),
                    const SizedBox(height: 8),
                    Text(
                      '${formatDateTime(r.createdAt)}${r.model.isEmpty ? '' : ' • ${r.model}'}',
                      style: theme.textTheme.bodySmall,
                      textAlign: TextAlign.center,
                    ),
                  ],
                ),
              ),
            ),
            if (r.status == CvReviewStatus.failed)
              Card(
                color: theme.colorScheme.errorContainer,
                child: ListTile(
                  leading: const Icon(Icons.error_outline),
                  title: const Text('Analýza se nezdařila'),
                  subtitle: Text(r.errorMessage ?? 'Zkuste to prosím znovu.'),
                ),
              ),
            if (result != null) ...[
              if (result.summary.isNotEmpty) ...[
                const SectionHeader('Shrnutí'),
                Text(result.summary),
              ],
              if (result.strengths.isNotEmpty)
                _BulletCard(
                  icon: Icons.check_circle_outline,
                  color: context.statusColors.success,
                  title: 'Silné stránky',
                  items: result.strengths,
                ),
              if (result.improvements.isNotEmpty)
                _BulletCard(
                  icon: Icons.lightbulb_outline,
                  color: context.statusColors.warning,
                  title: 'Doporučení ke zlepšení',
                  items: result.improvements,
                ),
              if (result.extractedSkills.isNotEmpty) ...[
                const SectionHeader('Rozpoznané dovednosti'),
                Wrap(
                  spacing: 8,
                  runSpacing: 4,
                  children: [for (final s in result.extractedSkills) Chip(label: Text(s))],
                ),
              ],
              if (result.sectionFeedback.isNotEmpty) ...[
                const SectionHeader('Hodnocení po sekcích'),
                for (final s in result.sectionFeedback)
                  Card(
                    child: ListTile(
                      title: Text(s.sectionName),
                      subtitle: Text(s.feedback),
                      trailing: s.score == null
                          ? null
                          : Text('${s.score}',
                              style: theme.textTheme.titleLarge
                                  ?.copyWith(color: _scoreColor(context, s.score!))),
                    ),
                  ),
              ],
            ],
          ],
        );
      },
    );
  }
}

class _BulletCard extends StatelessWidget {
  const _BulletCard({
    required this.icon,
    required this.color,
    required this.title,
    required this.items,
  });

  final IconData icon;
  final Color color;
  final String title;
  final List<String> items;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: Card(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(children: [
                Icon(icon, color: color),
                const SizedBox(width: 8),
                Text(title, style: Theme.of(context).textTheme.titleMedium),
              ]),
              const SizedBox(height: 8),
              for (final item in items)
                Padding(
                  padding: const EdgeInsets.only(bottom: 6),
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Text('•  '),
                      Expanded(child: Text(item)),
                    ],
                  ),
                ),
            ],
          ),
        ),
      ),
    );
  }
}
