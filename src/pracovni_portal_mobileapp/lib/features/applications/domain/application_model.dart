DateTime? _dt(Object? v) => v == null ? null : DateTime.parse(v as String);

enum ApplicationStatus {
  submitted('submitted', 'Odesláno'),
  inProgress('in_progress', 'Probíhá'),
  rejected('rejected', 'Zamítnuto'),
  accepted('accepted', 'Přijato'),
  withdrawn('withdrawn', 'Staženo');

  const ApplicationStatus(this.apiValue, this.label);
  final String apiValue;
  final String label;

  bool get isClosed => this == rejected || this == accepted || this == withdrawn;

  static ApplicationStatus parse(String? value) => ApplicationStatus.values
      .firstWhere((e) => e.apiValue == value, orElse: () => ApplicationStatus.submitted);
}

enum StageStatus {
  pending('pending', 'Čeká'),
  inProgress('in_progress', 'Probíhá'),
  passed('passed', 'Splněno'),
  failed('failed', 'Nesplněno'),
  skipped('skipped', 'Přeskočeno');

  const StageStatus(this.apiValue, this.label);
  final String apiValue;
  final String label;

  static StageStatus parse(String? value) => StageStatus.values
      .firstWhere((e) => e.apiValue == value, orElse: () => StageStatus.pending);
}

String stageKindLabel(String kind) => switch (kind) {
      'screening' => 'Screening',
      'interview' => 'Pohovor',
      'test' => 'Test',
      'offer' => 'Nabídka',
      _ => 'Jiné',
    };

/// Item of `GET /api/applications`.
class ApplicationSummary {
  const ApplicationSummary({
    required this.id,
    required this.jobOfferId,
    required this.jobTitle,
    required this.companyName,
    required this.status,
    required this.submittedAt,
    this.location,
    this.currentStageName,
    this.currentStageStatus,
  });

  final String id;
  final String jobOfferId;
  final String jobTitle;
  final String companyName;
  final String? location;
  final ApplicationStatus status;
  final String? currentStageName;
  final StageStatus? currentStageStatus;
  final DateTime submittedAt;

  factory ApplicationSummary.fromJson(Map<String, dynamic> json) => ApplicationSummary(
        id: json['id'] as String,
        jobOfferId: json['jobOfferId'] as String,
        jobTitle: json['jobTitle'] as String,
        companyName: json['companyName'] as String,
        location: json['location'] as String?,
        status: ApplicationStatus.parse(json['status'] as String?),
        currentStageName: json['currentStageName'] as String?,
        currentStageStatus: json['currentStageStatus'] == null
            ? null
            : StageStatus.parse(json['currentStageStatus'] as String?),
        submittedAt: DateTime.parse(json['submittedAt'] as String),
      );
}

class AttachedDocument {
  const AttachedDocument({
    required this.documentId,
    required this.kind,
    required this.originalFilename,
    required this.sizeBytes,
  });

  final String documentId;
  final String kind;
  final String originalFilename;
  final int sizeBytes;

  factory AttachedDocument.fromJson(Map<String, dynamic> json) => AttachedDocument(
        documentId: json['documentId'] as String,
        kind: json['kind'] as String,
        originalFilename: json['originalFilename'] as String,
        sizeBytes: (json['sizeBytes'] as num).toInt(),
      );
}

class ApplicationStage {
  const ApplicationStage({
    required this.stageId,
    required this.name,
    required this.kind,
    required this.position,
    required this.status,
    this.description,
    this.completedAt,
  });

  final String stageId;
  final String name;
  final String kind;
  final int position;
  final String? description;
  final StageStatus status;
  final DateTime? completedAt;

  bool get isInterview => kind == 'interview';

  /// The candidate may book/cancel an interview slot only while the stage is open.
  bool get isOpen => status == StageStatus.pending || status == StageStatus.inProgress;

  factory ApplicationStage.fromJson(Map<String, dynamic> json) => ApplicationStage(
        stageId: json['stageId'] as String,
        name: json['name'] as String,
        kind: json['kind'] as String,
        position: (json['position'] as num).toInt(),
        description: json['description'] as String?,
        status: StageStatus.parse(json['status'] as String?),
        completedAt: _dt(json['completedAt']),
      );
}

/// `GET /api/applications/{id}`.
class ApplicationDetail {
  const ApplicationDetail({
    required this.id,
    required this.jobOfferId,
    required this.jobTitle,
    required this.companyName,
    required this.status,
    required this.submittedAt,
    this.location,
    this.coverMessage,
    this.documents = const [],
    this.stages = const [],
    this.conversationId,
  });

  final String id;
  final String jobOfferId;
  final String jobTitle;
  final String companyName;
  final String? location;
  final ApplicationStatus status;
  final String? coverMessage;
  final List<AttachedDocument> documents;
  final List<ApplicationStage> stages;
  final String? conversationId;
  final DateTime submittedAt;

  factory ApplicationDetail.fromJson(Map<String, dynamic> json) => ApplicationDetail(
        id: json['id'] as String,
        jobOfferId: json['jobOfferId'] as String,
        jobTitle: json['jobTitle'] as String,
        companyName: json['companyName'] as String,
        location: json['location'] as String?,
        status: ApplicationStatus.parse(json['status'] as String?),
        coverMessage: json['coverMessage'] as String?,
        documents: (json['attachedDocuments'] as List<dynamic>? ?? [])
            .map((e) => AttachedDocument.fromJson(e as Map<String, dynamic>))
            .toList(),
        stages: ((json['stages'] as List<dynamic>? ?? [])
            .map((e) => ApplicationStage.fromJson(e as Map<String, dynamic>))
            .toList()
          ..sort((a, b) => a.position.compareTo(b.position))),
        conversationId: json['conversationId'] as String?,
        submittedAt: DateTime.parse(json['submittedAt'] as String),
      );
}

class InterviewSlot {
  const InterviewSlot({
    required this.id,
    required this.startsAt,
    required this.endsAt,
    this.location,
    this.meetingUrl,
  });

  final String id;
  final DateTime startsAt;
  final DateTime endsAt;
  final String? location;
  final String? meetingUrl;

  factory InterviewSlot.fromJson(Map<String, dynamic> json) => InterviewSlot(
        id: json['id'] as String,
        startsAt: DateTime.parse(json['startsAt'] as String),
        endsAt: DateTime.parse(json['endsAt'] as String),
        location: json['location'] as String?,
        meetingUrl: json['meetingUrl'] as String?,
      );
}

class InterviewBooking {
  const InterviewBooking({
    required this.id,
    required this.slotId,
    required this.status,
    required this.startsAt,
    required this.endsAt,
    this.location,
    this.meetingUrl,
  });

  final String id;
  final String slotId;
  final String status; // confirmed | cancelled | completed | no_show
  final DateTime startsAt;
  final DateTime endsAt;
  final String? location;
  final String? meetingUrl;

  bool get isConfirmed => status == 'confirmed';

  /// Only a confirmed booking that has not started yet can be cancelled.
  bool get canCancel => isConfirmed && startsAt.isAfter(DateTime.now());

  factory InterviewBooking.fromJson(Map<String, dynamic> json) => InterviewBooking(
        id: json['id'] as String,
        slotId: json['slotId'] as String,
        status: json['status'] as String,
        startsAt: DateTime.parse(json['startsAt'] as String),
        endsAt: DateTime.parse(json['endsAt'] as String),
        location: json['location'] as String?,
        meetingUrl: json['meetingUrl'] as String?,
      );
}

/// Slots offered for a stage plus the candidate's own bookings (incl. cancelled ones).
class InterviewOverview {
  const InterviewOverview({required this.slots, required this.bookings});

  final List<InterviewSlot> slots;
  final List<InterviewBooking> bookings;

  InterviewBooking? get activeBooking {
    for (final b in bookings) {
      if (b.isConfirmed) return b;
    }
    return null;
  }
}
