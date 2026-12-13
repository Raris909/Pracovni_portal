import 'package:flutter/material.dart';

import '../../core/network/list_page.dart';

class PageControls extends StatelessWidget {
  const PageControls({
    super.key,
    required this.offset,
    required this.hasNext,
    required this.onChanged,
  });

  final int offset;
  final bool hasNext;
  final ValueChanged<int> onChanged;

  @override
  Widget build(BuildContext context) {
    if (offset == 0 && !hasNext) return const SizedBox.shrink();
    return Row(
      mainAxisAlignment: MainAxisAlignment.spaceEvenly,
      children: [
        IconButton(
          tooltip: 'Předchozí stránka',
          icon: const Icon(Icons.chevron_left),
          onPressed: offset > 0 ? () => onChanged(offset - ListPage.size) : null,
        ),
        Text('Strana ${offset ~/ ListPage.size + 1}'),
        IconButton(
          tooltip: 'Další stránka',
          icon: const Icon(Icons.chevron_right),
          onPressed: hasNext ? () => onChanged(offset + ListPage.size) : null,
        ),
      ],
    );
  }
}
