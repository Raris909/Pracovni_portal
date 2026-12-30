import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';

import '../../../shared/widgets/company_avatar.dart';
import '../../../shared/widgets/state_views.dart';
import '../../notifications/presentation/notifications_screen.dart';
import '../domain/job_offer_model.dart';
import 'jobs_feed_controller.dart';

class JobsFeedScreen extends ConsumerStatefulWidget {
  const JobsFeedScreen({super.key});

  @override
  ConsumerState<JobsFeedScreen> createState() => _JobsFeedScreenState();
}

class _JobsFeedScreenState extends ConsumerState<JobsFeedScreen> {
  final _scroll = ScrollController();

  @override
  void initState() {
    super.initState();
    _scroll.addListener(() {
      if (_scroll.position.extentAfter < 300) {
        ref.read(jobsFeedProvider.notifier).loadMore();
      }
    });
  }

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final state = ref.watch(jobsFeedProvider);
    final notifier = ref.read(jobsFeedProvider.notifier);
    final jobs = state.items;

    return Scaffold(
      appBar: AppBar(
        title: const Text('Pracovní nabídky'),
        actions: [
          const NotificationBell(),
          PopupMenuButton<JobSort>(
            tooltip: 'Řazení',
            icon: const Icon(Icons.sort),
            initialValue: state.sort,
            onSelected: notifier.setSort,
            itemBuilder: (_) => [
              for (final s in JobSort.values) PopupMenuItem(value: s, child: Text(s.label)),
            ],
          ),
        ],
      ),
      body: Column(
        children: [
          if (state.loading && state.items.isNotEmpty) const LinearProgressIndicator(),
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
            child: SearchBar(
              hintText: 'Hledat pozici, firmu nebo město',
              leading: const Icon(Icons.search),
              elevation: const WidgetStatePropertyAll(0),
              onChanged: notifier.setQuery,
            ),
          ),
          SizedBox(
            height: 52,
            child: ListView(
              scrollDirection: Axis.horizontal,
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
              children: [
                Padding(
                  padding: const EdgeInsets.only(right: 8),
                  child: FilterChip(
                    label: const Text('Vše'),
                    selected: state.workMode == null,
                    onSelected: (_) => notifier.setWorkMode(null),
                  ),
                ),
                for (final mode in WorkMode.values)
                  Padding(
                    padding: const EdgeInsets.only(right: 8),
                    child: FilterChip(
                      label: Text(mode.label),
                      selected: state.workMode == mode,
                      onSelected: (_) => notifier.setWorkMode(mode),
                    ),
                  ),
              ],
            ),
          ),
          Expanded(child: _body(state, notifier, jobs)),
        ],
      ),
    );
  }

  Widget _body(JobsFeedState state, JobsFeedNotifier notifier, List<JobOfferSummary> jobs) {
    if (state.loading && state.items.isEmpty) {
      return const Center(child: CircularProgressIndicator());
    }
    if (state.error != null && state.items.isEmpty) {
      return ErrorView(error: state.error!, onRetry: notifier.refresh);
    }
    return RefreshIndicator(
      onRefresh: notifier.refresh,
      child: jobs.isEmpty
          ? ListView(
              children: [
                SizedBox(
                  height: 320,
                  child: EmptyView(
                    icon: Icons.work_off_outlined,
                    title: 'Žádné nabídky',
                    message: state.hasActiveFilter
                        ? 'Zkuste upravit hledání nebo filtr.'
                        : 'Aktuálně nejsou zveřejněny žádné pracovní nabídky.',
                  ),
                ),
              ],
            )
          : ListView.separated(
              controller: _scroll,
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(16, 4, 16, 16),
              itemCount: jobs.length + 1,
              separatorBuilder: (_, __) => const SizedBox(height: 8),
              itemBuilder: (context, index) {
                if (index == jobs.length) return _footer(state, notifier);
                return _JobCard(job: jobs[index]);
              },
            ),
    );
  }

  Widget _footer(JobsFeedState state, JobsFeedNotifier notifier) {
    if (state.loadingMore) {
      return const Padding(
          padding: EdgeInsets.all(16), child: Center(child: CircularProgressIndicator()));
    }
    if (state.loadMoreError != null) {
      return TextButton.icon(
        onPressed: notifier.loadMore,
        icon: const Icon(Icons.refresh),
        label: const Text('Nepodařilo se načíst další, zkusit znovu'),
      );
    }
    if (state.hasMore) {
      return TextButton(onPressed: notifier.loadMore, child: const Text('Načíst další'));
    }
    return const SizedBox(height: 8);
  }
}

class _JobCard extends StatelessWidget {
  const _JobCard({required this.job});

  final JobOfferSummary job;

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return Card(
      child: InkWell(
        borderRadius: BorderRadius.circular(18),
        onTap: () => context.push('/jobs/${job.id}'),
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Row(
            children: [
              CompanyAvatar(name: job.companyName),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(job.title,
                        style: theme.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w600)),
                    const SizedBox(height: 2),
                    Text(job.companyName, style: theme.textTheme.bodyMedium),
                    const SizedBox(height: 6),
                    Wrap(
                      spacing: 8,
                      runSpacing: 4,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        if (job.location != null && job.location!.isNotEmpty)
                          Row(mainAxisSize: MainAxisSize.min, children: [
                            Icon(Icons.place_outlined, size: 16, color: theme.colorScheme.outline),
                            const SizedBox(width: 2),
                            Text(job.location!, style: theme.textTheme.bodySmall),
                          ]),
                        Chip(
                          label: Text(job.workMode.label),
                          visualDensity: VisualDensity.compact,
                          padding: EdgeInsets.zero,
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              const Icon(Icons.chevron_right),
            ],
          ),
        ),
      ),
    );
  }
}
