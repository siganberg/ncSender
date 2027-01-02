<!--
  The light on the picture of every probe tab: the real probe's state, as the
  controller reports it, and what the connection test is waiting for.
-->
<template>
  <div class="aza__badge" :class="`is-${light.tone}`" role="status">
    <i></i>{{ light.text }}
  </div>
</template>

<script setup lang="ts">
import { computed } from 'vue';
import { probeLight, type ConnectionTestState } from './connection-test';

const props = defineProps<{
  probeActive: boolean;
  test: ConnectionTestState;
  ready: string;
  touching: string;
  testText: string;
}>();

const light = computed(() => probeLight(props.probeActive, props.test, {
  ready: props.ready, touching: props.touching, test: props.testText,
}));
</script>
