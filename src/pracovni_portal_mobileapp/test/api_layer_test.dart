import 'dart:convert';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:pracovni_portal_mobileapp/core/network/api_client.dart';
import 'package:pracovni_portal_mobileapp/core/storage/token_storage.dart';
import 'package:pracovni_portal_mobileapp/features/applications/data/application_repository.dart';
import 'package:pracovni_portal_mobileapp/features/applications/domain/application_model.dart';
import 'package:pracovni_portal_mobileapp/features/auth/domain/user_model.dart';
import 'package:pracovni_portal_mobileapp/features/auth/presentation/auth_controller.dart';
import 'package:pracovni_portal_mobileapp/features/chat/data/chat_repository.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/data/jobs_repository.dart';
import 'package:pracovni_portal_mobileapp/features/jobs/domain/job_offer_model.dart';
import 'package:pracovni_portal_mobileapp/features/profile/data/profile_repository.dart';

/// Integration-style tests of the whole client API layer (repository -> Dio -> interceptors -> error
/// mapping -> models) against a fake HTTP adapter, so they check the real requests the app sends
/// (paths, methods, query parameters, bodies, headers) without needing a running backend.
class _FakeAdapter implements HttpClientAdapter {
  _FakeAdapter(this._respond);

  final ResponseBody Function(RequestOptions options) _respond;
  final List<RequestOptions> requests = [];

  @override
  Future<ResponseBody> fetch(
    RequestOptions options,
    Stream<Uint8List>? requestStream,
    Future<void>? cancelFuture,
  ) async {
    requests.add(options);
    return _respond(options);
  }

  @override
  void close({bool force = false}) {}
}

ResponseBody _json(Object body, {int status = 200}) => ResponseBody.fromString(
      jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: [Headers.jsonContentType],
      },
    );

ResponseBody _empty(int status) => ResponseBody.fromString('', status);

Dio _dioWith(_FakeAdapter adapter) {
  final dio = Dio(BaseOptions(baseUrl: 'http://test'));
  dio.httpClientAdapter = adapter;
  return dio;
}

class _MemoryStorage extends TokenStorage {
  AuthSession? stored;

  @override
  Future<AuthSession?> read() async => stored;

  @override
  Future<void> write(AuthSession session) async => stored = session;

  @override
  Future<void> clear() async => stored = null;
}

const _profileJson = {
  'userId': 'u1',
  'email': 'jan@example.cz',
  'firstName': 'Jan',
  'lastName': 'Novák',
};

const _documentJson = {
  'id': 'd1',
  'kind': 'cv',
  'originalFilename': 'cv.pdf',
  'mimeType': 'application/pdf',
  'sizeBytes': 1024,
  'isCurrentCv': true,
  'createdAt': '2026-12-01T10:00:00+00:00',
};

void main() {
  test('requests the next page and applies filters on the server', () async {
    final adapter = _FakeAdapter((_) => _json([]));
    final dio = _dioWith(adapter);
    final applications = ApplicationRepository(dio);
    final profile = ProfileRepository(dio);
    await applications.getMyApplications(offset: 20, status: ApplicationStatus.inProgress);
    await applications.getMyApplications(jobOfferId: 'j1');
    await profile.getDocuments(offset: 40);
    await profile.getReviews(offset: 20);
    expect(adapter.requests.map((r) => r.queryParameters), [
      {'offset': 20, 'limit': 21, 'status': 'in_progress'},
      {'offset': 0, 'limit': 1, 'jobOfferId': 'j1'},
      {'offset': 40, 'limit': 21, 'currentFirst': true},
      {'offset': 20, 'limit': 21},
    ]);
  });

  group('Jobs API', () {
    test('sends search, filter, sort and paging as query parameters', () async {
      final adapter = _FakeAdapter((_) => _json([
            {
              'id': 'j1',
              'title': 'Flutter vývojář',
              'companyName': 'TechNova',
              'location': 'Praha',
              'workMode': 'remote',
            }
          ]));
      final repo = JobsRepository(_dioWith(adapter));

      final jobs = await repo.getPublishedJobs(
        offset: 20,
        limit: 20,
        query: '  flutter ',
        workMode: WorkMode.remote,
        sort: JobSort.salaryDesc,
      );

      final request = adapter.requests.single;
      expect(request.method, 'GET');
      expect(request.path, '/api/jobs');
      expect(request.queryParameters, {
        'offset': 20,
        'limit': 20,
        'q': 'flutter',
        'workMode': 'remote',
        'sort': 'salary_desc',
      });
      expect(jobs.single.title, 'Flutter vývojář');
      expect(jobs.single.workMode, WorkMode.remote);
    });

    test('a blank search is not sent to the server', () async {
      final adapter = _FakeAdapter((_) => _json([]));
      await JobsRepository(_dioWith(adapter)).getPublishedJobs(offset: 0, limit: 20, query: '   ');

      expect(adapter.requests.single.queryParameters.containsKey('q'), isFalse);
      expect(adapter.requests.single.queryParameters.containsKey('workMode'), isFalse);
    });
  });

  group('Profile API', () {
    test('reads the profile from /api/profile', () async {
      final adapter = _FakeAdapter((_) => _json(_profileJson));

      final profile = await ProfileRepository(_dioWith(adapter)).getProfile();

      expect(adapter.requests.single.path, '/api/profile');
      expect(adapter.requests.single.method, 'GET');
      expect(profile.fullName, 'Jan Novák');
    });

    test('sends optional fields as null and trims values when saving the profile', () async {
      final adapter = _FakeAdapter((_) => _json(_profileJson));

      await ProfileRepository(_dioWith(adapter)).updateProfile(
        firstName: ' Jan ',
        lastName: 'Novák',
        phone: '   ',
        headline: 'Mobilní vývojář',
        skills: const ['Flutter', 'Dart'],
      );

      final request = adapter.requests.single;
      expect(request.method, 'PUT');
      expect(request.path, '/api/profile');
      final body = request.data as Map<String, dynamic>;
      expect(body['firstName'], 'Jan');
      expect(body['phone'], isNull);
      expect(body['skills'], ['Flutter', 'Dart']);
    });

    test('uploads a CV as multipart field "file" and marks it as current', () async {
      final adapter = _FakeAdapter((_) => _json(_documentJson, status: 201));

      final doc = await ProfileRepository(_dioWith(adapter))
          .uploadCv(filename: 'cv.pdf', bytes: const [1, 2, 3]);

      final request = adapter.requests.single;
      expect(request.method, 'POST');
      expect(request.path, '/api/profile/cv');
      expect(request.queryParameters, {'setAsCurrent': true});
      final form = request.data as FormData;
      expect(form.files.single.key, 'file');
      expect(form.files.single.value.filename, 'cv.pdf');
      expect(doc.isCurrentCv, isTrue);
    });

    test('starts an AI review on /api/profile/cv/reviews', () async {
      final adapter = _FakeAdapter((_) => _json({
            'id': 'r1',
            'documentId': 'd1',
            'status': 'succeeded',
            'provider': 'gemini',
            'model': 'm',
            'score': 80,
            'result': {'summary': 'OK'},
            'createdAt': '2026-12-01T10:00:00+00:00',
          }, status: 201));

      final review = await ProfileRepository(_dioWith(adapter)).createReview();

      expect(adapter.requests.single.method, 'POST');
      expect(adapter.requests.single.path, '/api/profile/cv/reviews');
      expect(review.score, 80);
    });
  });

  group('Applications API', () {
    test('submits an application with a trimmed cover message and chosen documents', () async {
      final adapter = _FakeAdapter((_) => _json({'id': 'a1'}, status: 201));

      final id = await ApplicationRepository(_dioWith(adapter)).submitApplication(
        jobOfferId: 'j1',
        coverMessage: '  Dobrý den  ',
        documentIds: const ['d1'],
      );

      final request = adapter.requests.single;
      expect(request.method, 'POST');
      expect(request.path, '/api/jobs/j1/applications');
      expect(request.data, {'coverMessage': 'Dobrý den', 'documentIds': ['d1']});
      expect(id, 'a1');
    });

    test('a blank cover message is sent as null', () async {
      final adapter = _FakeAdapter((_) => _json({'id': 'a1'}, status: 201));

      await ApplicationRepository(_dioWith(adapter))
          .submitApplication(jobOfferId: 'j1', coverMessage: '   ', documentIds: const ['d1']);

      expect((adapter.requests.single.data as Map)['coverMessage'], isNull);
    });

    test('books and cancels an interview slot on the stage endpoints', () async {
      final adapter = _FakeAdapter((_) => _empty(204));
      final repo = ApplicationRepository(_dioWith(adapter));

      await repo.bookSlot('a1', 's1', 'slot1');
      await repo.cancelBooking('a1', 's1', 'b1');

      expect(adapter.requests[0].method, 'POST');
      expect(adapter.requests[0].path, '/api/applications/a1/stages/s1/bookings');
      expect(adapter.requests[0].data, {'slotId': 'slot1'});
      expect(adapter.requests[1].method, 'DELETE');
      expect(adapter.requests[1].path, '/api/applications/a1/stages/s1/bookings/b1');
    });
  });

  group('Chat API', () {
    test('sends a trimmed message and parses the stored message', () async {
      final adapter = _FakeAdapter((_) => _json({
            'id': 'm1',
            'conversationId': 'c1',
            'senderId': 'u1',
            'senderName': 'Jan Novák',
            'content': 'Ahoj',
            'sentAt': '2026-12-01T10:00:00+00:00',
          }, status: 201));

      final message = await ChatRepository(_dioWith(adapter)).sendMessage('c1', '  Ahoj ');

      final request = adapter.requests.single;
      expect(request.method, 'POST');
      expect(request.path, '/api/chat/conversations/c1/messages');
      expect(request.data, {'content': 'Ahoj'});
      expect(message.content, 'Ahoj');
    });
  });

  group('Error mapping', () {
    ApplicationRepository repoReturning(ResponseBody Function() response) =>
        ApplicationRepository(_dioWith(_FakeAdapter((_) => response())));

    test('uses the message sent by the server', () async {
      final repo = repoReturning(() => _json({'message': 'Přihláška už existuje.'}, status: 409));

      await expectLater(
        repo.submitApplication(jobOfferId: 'j1', documentIds: const ['d1']),
        throwsA(isA<ApiException>()
            .having((e) => e.message, 'message', 'Přihláška už existuje.')
            .having((e) => e.statusCode, 'statusCode', 409)
            .having((e) => e.isConflict, 'isConflict', isTrue)),
      );
    });

    test('flattens ASP.NET validation errors', () async {
      final repo = repoReturning(() => _json({
            'title': 'One or more validation errors occurred.',
            'errors': {
              'Phone': ['Telefon smí obsahovat jen číslice.'],
            },
          }, status: 400));

      await expectLater(
        repo.submitApplication(jobOfferId: 'j1', documentIds: const ['d1']),
        throwsA(isA<ApiException>()
            .having((e) => e.message, 'message', 'Telefon smí obsahovat jen číslice.')),
      );
    });

    test('translates rate limiting (429) and missing bodies into Czech messages', () async {
      final tooMany = repoReturning(() => _empty(429));
      final notFound = repoReturning(() => _empty(404));

      await expectLater(
        tooMany.getMyApplications(),
        throwsA(isA<ApiException>().having((e) => e.message, 'message', contains('Příliš mnoho'))),
      );
      await expectLater(
        notFound.getMyApplications(),
        throwsA(isA<ApiException>().having((e) => e.isNotFound, 'isNotFound', isTrue)),
      );
    });
  });

  group('Authentication of requests', () {
    test('adds the bearer token and signs the user out when the API answers 401', () async {
      final storage = _MemoryStorage()
        ..stored = AuthSession(
          accessToken: 'jwt-token',
          expiresAt: DateTime.now().add(const Duration(minutes: 30)),
          user: const AppUser(
              id: 'u1', email: 'jan@example.cz', firstName: 'Jan', lastName: 'Novák', role: 'candidate'),
        );
      final container = ProviderContainer(overrides: [tokenStorageProvider.overrideWithValue(storage)]);
      addTearDown(container.dispose);

      container.read(authControllerProvider);
      await Future<void>.delayed(Duration.zero); // session restore
      expect(container.read(authControllerProvider).status, AuthStatus.authenticated);

      final adapter = _FakeAdapter(
        (options) => options.path == '/api/profile' ? _empty(401) : _json(<Object>[]),
      );
      final dio = container.read(dioProvider);
      dio.httpClientAdapter = adapter;

      await dio.get<dynamic>('/api/chat/conversations');
      expect(adapter.requests.first.headers['Authorization'], 'Bearer jwt-token');

      await expectLater(dio.get<dynamic>('/api/profile'), throwsA(isA<DioException>()));
      await Future<void>.delayed(Duration.zero);

      expect(container.read(authControllerProvider).status, AuthStatus.unauthenticated);
      expect(storage.stored, isNull);
    });

    test('sends no Authorization header without a session', () async {
      final container = ProviderContainer(overrides: [
        tokenStorageProvider.overrideWithValue(_MemoryStorage()),
      ]);
      addTearDown(container.dispose);
      final adapter = _FakeAdapter((_) => _json(<Object>[]));
      final dio = container.read(dioProvider);
      dio.httpClientAdapter = adapter;

      await dio.get<dynamic>('/api/jobs');

      expect(adapter.requests.single.headers.containsKey('Authorization'), isFalse);
    });
  });
}
