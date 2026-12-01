import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/network/api_client.dart';
import '../domain/job_offer_model.dart';

class JobsRepository {
  JobsRepository(this._dio);

  final Dio _dio;

  /// `GET /api/jobs` – published offers with an open deadline; search, filter and sort run on the server.
  Future<List<JobOfferSummary>> getPublishedJobs({
    required int offset,
    required int limit,
    String? query,
    WorkMode? workMode,
    JobSort sort = JobSort.newest,
  }) {
    return apiCall(() async {
      final q = query?.trim() ?? '';
      final response = await _dio.get<List<dynamic>>(
        '/api/jobs',
        queryParameters: {
          'offset': offset,
          'limit': limit,
          if (q.isNotEmpty) 'q': q,
          if (workMode != null) 'workMode': workMode.apiValue,
          'sort': sort.apiValue,
        },
      );
      return response.data!
          .map((e) => JobOfferSummary.fromJson(e as Map<String, dynamic>))
          .toList();
    });
  }

  /// `GET /api/jobs/{id}`
  Future<JobOfferDetail> getJobById(String id) {
    return apiCall(() async {
      final response = await _dio.get<Map<String, dynamic>>('/api/jobs/$id');
      return JobOfferDetail.fromJson(response.data!);
    });
  }
}

final jobsRepositoryProvider =
    Provider<JobsRepository>((ref) => JobsRepository(ref.watch(dioProvider)));
