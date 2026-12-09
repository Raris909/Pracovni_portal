import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/config/app_config.dart';
import '../data/jobs_repository.dart';
import '../domain/job_offer_model.dart';

class JobsFeedState {
  const JobsFeedState({
    this.items = const [],
    this.loading = true,
    this.loadingMore = false,
    this.hasMore = true,
    this.error,
    this.loadMoreError,
    this.query = '',
    this.workMode,
    this.sort = JobSort.newest,
  });

  final List<JobOfferSummary> items;
  final bool loading;
  final bool loadingMore;
  final bool hasMore;
  final Object? error;
  final Object? loadMoreError;
  final String query;
  final WorkMode? workMode;
  final JobSort sort;

  bool get hasActiveFilter => query.trim().isNotEmpty || workMode != null;

  JobsFeedState copyWith({
    List<JobOfferSummary>? items,
    bool? loading,
    bool? loadingMore,
    bool? hasMore,
    Object? error,
    Object? loadMoreError,
    bool clearError = false,
    bool clearLoadMoreError = false,
    String? query,
    WorkMode? workMode,
    bool clearWorkMode = false,
    JobSort? sort,
  }) =>
      JobsFeedState(
        items: items ?? this.items,
        loading: loading ?? this.loading,
        loadingMore: loadingMore ?? this.loadingMore,
        hasMore: hasMore ?? this.hasMore,
        error: clearError ? null : (error ?? this.error),
        loadMoreError: clearLoadMoreError ? null : (loadMoreError ?? this.loadMoreError),
        query: query ?? this.query,
        workMode: clearWorkMode ? null : (workMode ?? this.workMode),
        sort: sort ?? this.sort,
      );
}

class JobsFeedNotifier extends AutoDisposeNotifier<JobsFeedState> {
  Timer? _debounce;
  int _requestId = 0; // drops responses of outdated requests (fast typing, filter changes)

  @override
  JobsFeedState build() {
    ref.onDispose(() => _debounce?.cancel());
    Future.microtask(refresh);
    return const JobsFeedState();
  }

  JobsRepository get _repo => ref.read(jobsRepositoryProvider);

  Future<void> refresh() async {
    final id = ++_requestId;
    state = state.copyWith(loading: true, clearError: true, clearLoadMoreError: true);
    try {
      final page = await _repo.getPublishedJobs(
        offset: 0,
        limit: AppConfig.jobsPageSize,
        query: state.query,
        workMode: state.workMode,
        sort: state.sort,
      );
      if (id != _requestId) return;
      state = state.copyWith(
        items: page,
        loading: false,
        hasMore: page.length == AppConfig.jobsPageSize,
      );
    } catch (e) {
      if (id != _requestId) return;
      state = state.copyWith(loading: false, error: e);
    }
  }

  Future<void> loadMore() async {
    if (state.loading || state.loadingMore || !state.hasMore) return;
    final id = _requestId;
    state = state.copyWith(loadingMore: true, clearLoadMoreError: true);
    try {
      final page = await _repo.getPublishedJobs(
        offset: state.items.length,
        limit: AppConfig.jobsPageSize,
        query: state.query,
        workMode: state.workMode,
        sort: state.sort,
      );
      if (id != _requestId) return;
      state = state.copyWith(
        items: [...state.items, ...page],
        loadingMore: false,
        hasMore: page.length == AppConfig.jobsPageSize,
      );
    } catch (e) {
      if (id != _requestId) return;
      state = state.copyWith(loadingMore: false, loadMoreError: e);
    }
  }

  /// Search is sent to the API after a short pause in typing.
  void setQuery(String query) {
    state = state.copyWith(query: query);
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 400), refresh);
  }

  void setWorkMode(WorkMode? mode) {
    state = mode == null ? state.copyWith(clearWorkMode: true) : state.copyWith(workMode: mode);
    refresh();
  }

  void setSort(JobSort sort) {
    state = state.copyWith(sort: sort);
    refresh();
  }
}

final jobsFeedProvider =
    AutoDisposeNotifierProvider<JobsFeedNotifier, JobsFeedState>(JobsFeedNotifier.new);

final jobDetailProvider = FutureProvider.autoDispose.family<JobOfferDetail, String>(
  (ref, id) => ref.watch(jobsRepositoryProvider).getJobById(id),
);
