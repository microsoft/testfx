import assert from 'node:assert/strict';

export function measureNative(events, { comparisonReads = false } = {}) {
  const seen = new Map();
  const unique = [];
  for (const [index, event] of events.entries()) {
    const id = event.id ?? `unidentified-event-${index}`;
    if (seen.has(id)) {
      assert.deepEqual(event, seen.get(id), 'Duplicate native event ID with conflicting content');
    } else {
      seen.set(id, event);
      unique.push(event);
    }
  }
  const usages = unique.filter(e => e.type === 'assistant.usage');
  if (!usages.length) return null;
  const sum = select => usages.reduce((total, e) => total + select(e.data), 0);
  const snapshot = unique.filter(e => e.type === 'session.shutdown').at(-1)?.data?.accountingSnapshot;
  const toolEvents = unique.filter(e => e.type === 'tool.execution_start');
  const readEvents = toolEvents.filter(e => {
    if (['view', 'read_file', 'rg', 'glob', 'grep'].includes(e.data.toolName)) return true;
    const command = e.data.arguments?.command ?? '';
    return /node\s+view\.mjs|Get-Content|readFile|Select-String|rg\s|grep\s|cat\s/i.test(command)
      || (comparisonReads && /node\s+observe\.mjs|Get-ChildItem|Get-Item|Test-Path|ReadAll(?:Bytes|Text)/i.test(command));
  });
  const inputTokens = sum(d => d.inputTokens);
  const outputTokens = sum(d => d.outputTokens);
  const cacheReadTokens = usages.every(e => e.data.cacheReadTokens != null)
    ? sum(d => d.cacheReadTokens) : null;
  const cacheWriteTokens = usages.every(e => e.data.cacheWriteTokens != null)
    ? sum(d => d.cacheWriteTokens) : null;
  const details = snapshot?.tokenDetails;
  let reconciledToShutdown = false;
  if (details) {
    assert.equal(inputTokens,
      details.input.tokenCount + (details.cache_read?.tokenCount ?? 0) + (details.cache_write?.tokenCount ?? 0),
      'Unique usage input must reconcile to provider shutdown accounting');
    assert.equal(outputTokens, details.output.tokenCount, 'Unique usage output must reconcile to provider accounting');
    reconciledToShutdown = true;
  }
  return {
    tokenUsage: { inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens, callCount: usages.length },
    turnCount: unique.filter(e => e.type === 'assistant.turn_end').length,
    toolCallCount: toolEvents.length, toolReadCalls: readEvents.length,
    duplicateEventDeliveries: events.length - unique.length, uniqueEventCount: unique.length,
    rawEventCount: events.length, reconciledToShutdown,
    billing: snapshot ?? null,
  };
}
