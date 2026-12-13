class ListPage<T> {
  ListPage(List<T> rows)
      : items = rows.take(size).toList(),
        hasNext = rows.length > size;

  static const size = 20;
  final List<T> items;
  final bool hasNext;

  static Map<String, dynamic> query(int offset) =>
      {'offset': offset, 'limit': size + 1};
}
