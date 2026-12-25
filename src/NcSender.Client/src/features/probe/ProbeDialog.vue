<!--
  This file is part of ncSender.

  ncSender is free software: you can redistribute it and/or modify
  it under the terms of the GNU General Public License as published by
  the Free Software Foundation, either version 3 of the License, or
  (at your option) any later version.

  ncSender is distributed in the hope that it will be useful,
  but WITHOUT ANY WARRANTY; without even the implied warranty of
  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
  GNU General Public License for more details.

  You should have received a copy of the GNU General Public License
  along with ncSender. If not, see <https://www.gnu.org/licenses/>.
-->

<template>
  <Dialog v-if="show" @close="handleClose" :show-header="false" width="1240px" height="90vh" max-width="96vw" :close-on-backdrop-click="false">
    <div class="probe-dialog">
      <aside class="probe-sidebar">
        <div class="probe-sidebar__header">
          <span class="probe-sidebar__eyebrow">ncSender</span>
          <span class="probe-sidebar__title">Probe</span>
        </div>
        <nav class="probe-sidebar__nav">
          <button
            v-for="tab in probeTabs"
            :key="tab.id"
            type="button"
            class="probe-tab"
            :class="{ active: probeType === tab.id }"
            :disabled="isProbing"
            @click="probeType = tab.id"
          >
            <span class="probe-tab__icon" v-html="tab.icon"></span>
            <span class="probe-tab__label">{{ tab.label }}</span>
            <span v-if="probeType === tab.id" class="probe-tab__caret" aria-hidden="true"></span>
          </button>
        </nav>
        <div class="probe-sidebar__footer">
          <button class="probe-sidebar__close" :disabled="isProbing" @click="handleClose">Close</button>
        </div>
      </aside>

      <section class="probe-main">
        <header class="probe-main__header">
          <h2 class="probe-main__title">{{ activeTab.label }}</h2>
          <p v-if="!picturePanel" class="probe-main__instructions">Position the probe needle as shown in the image. Push the probe needle gently to test that it triggers properly (green light should activate). Ensure the probe is positioned correctly for the selected probing axis.</p>
          <div v-if="!picturePanel" class="probe-header-cards">
            <div class="probe-header-card">
              <div class="probe-coords">
                <div class="probe-coords__title">Work Coordinates</div>
                <div v-for="axis in coordAxes" :key="axis" class="probe-coords__cell">
                  <span class="probe-coords__axis">{{ axis.toUpperCase() }}</span>
                  <span class="probe-coords__value">{{ formatCoord(appStore.status.workCoords[axis]) }}</span>
                </div>
              </div>
            </div>
            <div class="probe-header-card">
              <div class="probe-jog">
                <StepControl
                  :current-step="jogStep"
                  :step-options="stepOptions"
                  :current-feed-rate="jogFeedRate"
                  @update:step="jogStep = $event"
                  @update:feedRate="jogFeedRate = $event"
                />
                <JogControls
                  :current-step="jogStep"
                  :feed-rate="jogFeedRate"
                  :disabled="isProbing"
                  custom-class="jog-controls-probe"
                  @center-click="handleCenterClick"
                />
              </div>
            </div>
          </div>
        </header>

        <div class="probe-main__body" :class="{ 'probe-main__body--picture': picturePanel }">
          <component
            :is="picturePanelComponent"
            v-if="picturePanel"
            :center-axes="centerAxes"
            :probe-z-first="probeZFirst"
            :measure-only="pictureMeasureOnly"
            :both="touchesBothWalls"
            v-model:axis="probingAxis"
            v-model:mode="ncZeroAirMode"
            v-model:corner="selectedCorner"
            v-model:side="selectedSide"
            :is-probing="isProbing"
            :probe-active="props.probeActive"
          >
            <template #fields>
              <template v-if="probeType === '3d-probe'">
                <div class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">Tip Diameter</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="ballPointDiameterInput"
                          :step="touchStepCoarse"
                          :min="lim(0.1)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.ballPointDiameter"
                          @update:model-value="ballPointDiameterInput = $event; validateBallPointDiameter()"
                          @change="handleBallPointDiameterBlur()"
                        />
                        <span v-if="errors.ballPointDiameter" class="probe-error-tooltip">{{ errors.ballPointDiameter }}</span>
                      </div>
                  </div>

                  <div v-if="['XYZ', 'Center - Inner', 'Center - Outer'].includes(probingAxis)" class="probe-control-group">
                    <label class="probe-label">Z-Plunge</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="zPlungeInput"
                          :step="touchStepCoarse"
                          :min="lim(1)"
                          :max="lim(15)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.zPlunge"
                          @update:model-value="zPlungeInput = $event; validateZPlunge()"
                          @change="handleZPlungeBlur()"
                        />
                        <span v-if="errors.zPlunge" class="probe-error-tooltip">{{ errors.zPlunge }}</span>
                      </div>
                  </div>
                </div>

                <p v-if="['XYZ', 'Center - Inner', 'Center - Outer'].includes(probingAxis)" class="probe-help">{{ zPlungeBelowTop ? 'How far below the top the probe goes to touch the sides.' : 'How far the probe drops from where you start it to touch the sides. It goes back up to that height to move between sides.' }}</p>

                <div v-if="['Center - Inner', 'Center - Outer'].includes(probingAxis)" class="probe-control-row probe-control-row--half">
                  <div class="probe-control-group">
                    <label class="probe-label">Center Axes</label>
                    <SegmentedSlider
                      v-model="centerAxes"
                      :options="['X', 'XY', 'Y'].map((a) => ({ value: a, label: a }))"
                      :disabled="isProbing"
                    />
                  </div>
                </div>

                <div v-if="['Center - Inner', 'Center - Outer'].includes(probingAxis)" class="probe-control-row">
                  <div class="probe-control-group" :class="{ 'probe-control-group--inactive': !centerX }">
                    <label class="probe-label">X Dimension</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="xDimensionInput"
                          :step="touchStepCoarse"
                          :min="lim(3)"
                          :max="lim(1000)"
                          :unit="lengthUnit"
                          :disabled="isProbing || !centerX"
                          :invalid="!!errors.xDimension"
                          @update:model-value="xDimensionInput = $event; validateXDimension()"
                          @change="handleXDimensionBlur()"
                        />
                        <span v-if="errors.xDimension" class="probe-error-tooltip">{{ errors.xDimension }}</span>
                      </div>
                  </div>

                  <div class="probe-control-group" :class="{ 'probe-control-group--inactive': !centerY }">
                    <label class="probe-label">Y Dimension</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="yDimensionInput"
                          :step="touchStepCoarse"
                          :min="lim(3)"
                          :max="lim(1000)"
                          :unit="lengthUnit"
                          :disabled="isProbing || !centerY"
                          :invalid="!!errors.yDimension"
                          @update:model-value="yDimensionInput = $event; validateYDimension()"
                          @change="handleYDimensionBlur()"
                        />
                        <span v-if="errors.yDimension" class="probe-error-tooltip">{{ errors.yDimension }}</span>
                      </div>
                  </div>
                </div>

                <div class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">Z-Offset</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="zOffsetInput"
                          :step="touchStep"
                          :min="lim(-2)"
                          :max="lim(2)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.zOffset"
                          @update:model-value="zOffsetInput = $event; validateZOffset()"
                          @change="handleZOffsetBlur()"
                        />
                        <span v-if="errors.zOffset" class="probe-error-tooltip">{{ errors.zOffset }}</span>
                      </div>
                  </div>

                  <div v-if="probingAxis === 'Center - Outer'" class="probe-control-group">
                    <label class="probe-label">Probe Z First</label>
                    <label class="switch">
                      <input type="checkbox" v-model="probeZFirst" :disabled="isProbing" @change="handleProbeZFirstToggle">
                      <span class="slider"></span>
                    </label>
                  </div>
                </div>
                <!-- What the last Center probe measured, under the fields it was probed with -->
                <div v-if="measuredSize && measuredSize.axis === probingAxis" class="probe-hint probe-hint--result">
                  <svg class="probe-hint__icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M21.3 15.3a2.4 2.4 0 0 1 0 3.4l-2.6 2.6a2.4 2.4 0 0 1-3.4 0L2.7 8.7a2.41 2.41 0 0 1 0-3.4l2.6-2.6a2.41 2.41 0 0 1 3.4 0Z"/><path d="m14.5 12.5 2-2"/><path d="m11.5 9.5 2-2"/><path d="m8.5 6.5 2-2"/><path d="m17.5 15.5 2-2"/></svg>
                  <span><strong>Measured size:</strong> <template v-if="measuredSize.x != null">X {{ formatCoord(measuredSize.x) }}</template><template v-if="measuredSize.x != null && measuredSize.y != null"> × </template><template v-if="measuredSize.y != null">Y {{ formatCoord(measuredSize.y) }}</template> {{ lengthUnit }}</span>
                </div>
              </template>
              <template v-else-if="probeType === 'standard-block'">
                  <div class="probe-control-row">
                    <div v-if="['XYZ', 'Z'].includes(probingAxis)" class="probe-control-group">
                      <label class="probe-label">Z Thickness</label>
                      <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="zThicknessInput"
                          :step="touchStep"
                          :min="lim(1)"
                          :max="lim(80)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.zThickness"
                          @update:model-value="zThicknessInput = $event; validateZThickness()"
                          @change="handleZThicknessBlur()"
                        />
                        <span v-if="errors.zThickness" class="probe-error-tooltip">{{ errors.zThickness }}</span>
                      </div>
                    </div>

                    <div v-if="probingAxis !== 'Z'" class="probe-control-group">
                      <label class="probe-label">XY Thickness</label>
                      <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="xyThicknessInput"
                          :step="touchStep"
                          :min="lim(1)"
                          :max="lim(100)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.xyThickness"
                          @update:model-value="xyThicknessInput = $event; validateXYThickness()"
                          @change="handleXYThicknessBlur()"
                        />
                        <span v-if="errors.xyThickness" class="probe-error-tooltip">{{ errors.xyThickness }}</span>
                      </div>
                    </div>
                  </div>

                  <div v-if="probingAxis === 'XYZ'" class="probe-control-row">
                    <div class="probe-control-group">
                      <label class="probe-label">Edge Distance</label>
                      <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="edgeDistanceInput"
                          :step="touchStepCoarse"
                          :min="lim(1)"
                          :max="lim(100)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.edgeDistance"
                          @update:model-value="edgeDistanceInput = $event; validateEdgeDistance()"
                          @change="handleEdgeDistanceBlur()"
                        />
                        <span v-if="errors.edgeDistance" class="probe-error-tooltip">{{ errors.edgeDistance }}</span>
                      </div>
                    </div>

                    <div class="probe-control-group">
                      <label class="probe-label">Z Probe Distance</label>
                      <div class="probe-input-wrapper probe-stepper-field">
                        <ProbeStepper
                          :model-value="zProbeDistanceInput"
                          :step="touchStepCoarse"
                          :min="lim(1)"
                          :max="lim(30)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.zProbeDistance"
                          @update:model-value="zProbeDistanceInput = $event; validateZProbeDistance()"
                          @change="handleZProbeDistanceBlur()"
                        />
                        <span v-if="errors.zProbeDistance" class="probe-error-tooltip">{{ errors.zProbeDistance }}</span>
                      </div>
                    </div>
                  </div>
              </template>
              <template v-else-if="probeType === 'autozero-touch'">
                <div v-if="probingAxis !== 'Z'" class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">Rapid Movement</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                      <ProbeStepper
                        :model-value="rapidMovementInput"
                        :step="Number(feedStep)"
                        :min="feedLim(1000)"
                        :max="feedLim(5000)"
                        :unit="feedUnit"
                        :disabled="isProbing"
                        :invalid="!!errors.rapidMovement"
                        @update:model-value="rapidMovementInput = $event; validateRapidMovement()"
                        @change="handleRapidMovementBlur()"
                      />
                      <span v-if="errors.rapidMovement" class="probe-error-tooltip">{{ errors.rapidMovement }}</span>
                    </div>
                  </div>
                </div>
              </template>
              <template v-else-if="probeType === 'tool-length-setter'">
                <div class="probe-control-group">
                  <label class="probe-label">Tool Length Setter Height</label>
                  <div class="probe-input-wrapper probe-stepper-field">
                    <ProbeStepper
                      :model-value="zThicknessInput"
                      :step="touchStep"
                      :min="lim(1)"
                      :max="lim(80)"
                      :unit="lengthUnit"
                      :disabled="isProbing"
                      :invalid="!!errors.zThickness"
                      @update:model-value="zThicknessInput = $event; validateZThickness()"
                      @change="handleZThicknessBlur()"
                    />
                    <span v-if="errors.zThickness" class="probe-error-tooltip">{{ errors.zThickness }}</span>
                  </div>
                </div>

                <div class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">Retract Distance</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                      <ProbeStepper
                        :model-value="retractDistanceInput"
                        :step="touchStepCoarse"
                        :min="lim(0.1)"
                        :max="lim(20)"
                        :unit="lengthUnit"
                        :disabled="isProbing"
                        :invalid="!!errors.retractDistance"
                        @update:model-value="retractDistanceInput = $event; validateRetractDistance()"
                        @change="validateRetractDistance(); saveToolLengthSetterSetting('retractDistance', retractDistance, errors.retractDistance)"
                      />
                      <span v-if="errors.retractDistance" class="probe-error-tooltip">{{ errors.retractDistance }}</span>
                    </div>
                  </div>

                  <div class="probe-control-group">
                    <label class="probe-label">Second Probe Delay</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                      <ProbeStepper
                        :model-value="secondProbeDelay"
                        :step="0.1"
                        :min="0"
                        :max="5"
                        unit="s"
                        :disabled="isProbing"
                        :invalid="!!errors.secondProbeDelay"
                        @update:model-value="secondProbeDelay = $event; validateSecondProbeDelay()"
                        @change="validateSecondProbeDelay(); saveToolLengthSetterSetting('secondProbeDelay', secondProbeDelay, errors.secondProbeDelay)"
                      />
                      <span v-if="errors.secondProbeDelay" class="probe-error-tooltip">{{ errors.secondProbeDelay }}</span>
                    </div>
                  </div>
                </div>

                <div class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">First Probe Feedrate</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                      <ProbeStepper
                        :model-value="firstProbeFeedrateInput"
                        :step="Number(feedStep)"
                        :min="feedLim(1)"
                        :max="feedLim(5000)"
                        :unit="feedUnit"
                        :disabled="isProbing"
                        :invalid="!!errors.firstProbeFeedrate"
                        @update:model-value="firstProbeFeedrateInput = $event; validateFirstProbeFeedrate()"
                        @change="validateFirstProbeFeedrate(); saveToolLengthSetterSetting('firstProbeFeedrate', firstProbeFeedrate, errors.firstProbeFeedrate)"
                      />
                      <span v-if="errors.firstProbeFeedrate" class="probe-error-tooltip">{{ errors.firstProbeFeedrate }}</span>
                    </div>
                  </div>

                </div>

                <div class="probe-control-row">
                  <div class="probe-control-group">
                    <label class="probe-label">Second Probe Feedrate</label>
                    <div class="probe-input-wrapper probe-stepper-field">
                      <ProbeStepper
                        :model-value="secondProbeFeedrateInput"
                        :step="isImperial ? 0.5 : 5"
                        :min="feedLim(1)"
                        :max="feedLim(1000)"
                        :unit="feedUnit"
                        :disabled="isProbing"
                        :invalid="!!errors.secondProbeFeedrate"
                        @update:model-value="secondProbeFeedrateInput = $event; validateSecondProbeFeedrate()"
                        @change="validateSecondProbeFeedrate(); saveToolLengthSetterSetting('secondProbeFeedrate', secondProbeFeedrate, errors.secondProbeFeedrate)"
                      />
                      <span v-if="errors.secondProbeFeedrate" class="probe-error-tooltip">{{ errors.secondProbeFeedrate }}</span>
                    </div>
                  </div>
                </div>
              </template>
            </template>
            <template #plate>
              <div v-if="probeType === 'autozero-touch'" class="azp">
                <div class="azp__row">
                  <span v-if="!plateOpen" class="azp__sum">
                    Plate {{ plateShown(aztPlateThickness) }} {{ lengthUnit }} thick · pocket {{ plateShown(aztPocketSize) }} {{ lengthUnit }}
                    <span v-if="plateCustom" class="azp__tag">Custom</span>
                  </span>
                  <span v-else class="azp__sum azp__sum--title">
                    Plate size
                    <span v-if="plateCustom" class="azp__tag">Custom</span>
                  </span>
                  <span class="azp__acts">
                    <button v-if="plateOpen && plateCustom" type="button" class="azp__btn" :disabled="isProbing" @click="resetPlateSize()">Reset</button>
                    <button type="button" class="azp__btn" :disabled="isProbing" @click="plateOpen = !plateOpen">
                      {{ plateOpen ? 'Done' : 'Adjust' }}
                    </button>
                  </span>
                </div>
                <template v-if="plateOpen">
                  <div class="azp__pair">
                    <div class="probe-control-group">
                      <label class="probe-label">Thickness (Z)</label>
                      <div class="probe-input-wrapper probe-stepper-field" :class="{ 'azp__changed': aztPlateThickness !== AZT_THICKNESS }">
                        <ProbeStepper
                          :model-value="aztPlateThicknessInput"
                          :step="fineTouchStep"
                          :min="lim(1)"
                          :max="lim(10)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.aztPlateThickness"
                          @update:model-value="aztPlateThicknessInput = $event; validatePlateSize()"
                          @change="savePlateSize()"
                        />
                        <span v-if="errors.aztPlateThickness" class="probe-error-tooltip">{{ errors.aztPlateThickness }}</span>
                      </div>
                    </div>
                    <div class="probe-control-group">
                      <label class="probe-label">Pocket (X/Y)</label>
                      <div class="probe-input-wrapper probe-stepper-field" :class="{ 'azp__changed': aztPocketSize !== AZT_POCKET }">
                        <ProbeStepper
                          :model-value="aztPocketSizeInput"
                          :step="fineTouchStep"
                          :min="lim(40)"
                          :max="lim(50)"
                          :unit="lengthUnit"
                          :disabled="isProbing"
                          :invalid="!!errors.aztPocketSize"
                          @update:model-value="aztPocketSizeInput = $event; validatePlateSize()"
                          @change="savePlateSize()"
                        />
                        <span v-if="errors.aztPocketSize" class="probe-error-tooltip">{{ errors.aztPocketSize }}</span>
                      </div>
                    </div>
                  </div>
                  <p class="azp__hint">Measured with calipers. Standard is {{ plateShown(AZT_THICKNESS) }} {{ lengthUnit }} thick, {{ plateShown(AZT_POCKET) }} {{ lengthUnit }} pocket.</p>
                </template>
              </div>
            </template>
            <template #bit>
              <template v-if="probeType === 'autozero-touch'">
                  <div class="custom-dropdown" :class="{ 'custom-dropdown--open': dropdownOpen }">
                    <div
                      class="custom-dropdown__trigger"
                      @click="toggleDropdown"
                      :class="{ 'custom-dropdown__trigger--disabled': isProbing }"
                    >
                      <span class="custom-dropdown__value">{{ getDisplayValue() }}</span>
                      <span class="custom-dropdown__arrow">▼</span>
                    </div>

                    <div v-if="dropdownOpen" class="custom-dropdown__menu">
                      <!-- The tool in the spindle, when the Tool Library knows its diameter -->
                      <div
                        v-if="currentToolDiameter !== null"
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedBitDiameter === CURRENT_TOOL }"
                        @click="selectDiameter(CURRENT_TOOL)"
                      >
                        <span class="custom-dropdown__item-spacer"></span>
                        <span class="custom-dropdown__item-text">{{ currentToolLabel }}</span>
                      </div>
                      <!-- Auto and Tip options (cannot be removed) -->
                      <div
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedBitDiameter === 'Auto' }"
                        @click="selectDiameter('Auto')"
                      >
                        <span class="custom-dropdown__item-spacer"></span>
                        <span class="custom-dropdown__item-text">Auto</span>
                      </div>

                      <div
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedBitDiameter === 'Tip' }"
                        @click="selectDiameter('Tip')"
                      >
                        <span class="custom-dropdown__item-spacer"></span>
                        <span class="custom-dropdown__item-text">Tip</span>
                      </div>

                      <!-- Divider -->
                      <div v-if="customBitDiameters.length > 0" class="custom-dropdown__divider"></div>

                      <!-- Custom diameters (can be removed) -->
                      <div
                        v-for="diameter in customBitDiameters"
                        :key="diameter"
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedBitDiameter === diameter.toString() }"
                        @click="selectDiameter(diameter.toString())"
                      >
                        <button
                          class="custom-dropdown__remove"
                          @click.stop="removeCustomDiameter(diameter)"
                          title="Remove"
                        >
                          ×
                        </button>
                        <span class="custom-dropdown__item-text">{{ formatDiameter(diameter) }}</span>
                      </div>

                      <!-- Divider before custom input -->
                      <div class="custom-dropdown__divider"></div>

                      <!-- Custom diameter input -->
                      <div class="custom-dropdown__item custom-dropdown__item--input" @click.stop>
                        <UnitInput :unit="lengthUnit"
                          v-model="newCustomDiameter"
                          class="custom-dropdown__input"
                          :placeholder="`Custom diameter (${lengthUnit})`"
                          @click.stop
                          @keyup.enter="addCustomDiameter"
                        />
                        <button
                          @click.stop="addCustomDiameter"
                          class="custom-dropdown__add-btn"
                          :disabled="!newCustomDiameter || newCustomDiameter <= 0"
                        >
                          +Add
                        </button>
                      </div>
                    </div>
                  </div>
              </template>
              <template v-else>
                  <div class="custom-dropdown" :class="{ 'custom-dropdown--open': standardBlockDropdownOpen }">
                    <div
                      class="custom-dropdown__trigger"
                      @click="toggleStandardBlockDropdown"
                      :class="{ 'custom-dropdown__trigger--disabled': isProbing }"
                    >
                      <span class="custom-dropdown__value">{{ getStandardBlockDisplayValue() }}</span>
                      <span class="custom-dropdown__arrow">▼</span>
                    </div>

                    <div v-if="standardBlockDropdownOpen" class="custom-dropdown__menu">
                      <!-- The tool in the spindle, when the Tool Library knows its diameter -->
                      <div
                        v-if="currentToolDiameter !== null"
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedStandardBlockBitDiameter === CURRENT_TOOL }"
                        @click="selectStandardBlockDiameter(CURRENT_TOOL)"
                      >
                        <span class="custom-dropdown__item-spacer"></span>
                        <span class="custom-dropdown__item-text">{{ currentToolLabel }}</span>
                      </div>
                      <!-- Custom diameters (can be removed) -->
                      <div
                        v-for="diameter in standardBlockBitDiameters"
                        :key="diameter"
                        class="custom-dropdown__item"
                        :class="{ 'custom-dropdown__item--selected': selectedStandardBlockBitDiameter === diameter.toString() }"
                        @click="selectStandardBlockDiameter(diameter.toString())"
                      >
                        <button
                          class="custom-dropdown__remove"
                          @click.stop="removeStandardBlockDiameter(diameter)"
                          title="Remove"
                        >
                          ×
                        </button>
                        <span class="custom-dropdown__item-text">{{ formatDiameter(diameter) }}</span>
                      </div>

                      <!-- Divider before custom input -->
                      <div class="custom-dropdown__divider"></div>

                      <!-- Custom diameter input -->
                      <div class="custom-dropdown__item custom-dropdown__item--input" @click.stop>
                        <UnitInput :unit="lengthUnit"
                          v-model="newStandardBlockDiameter"
                          class="custom-dropdown__input"
                          :placeholder="`Custom diameter (${lengthUnit})`"
                          @click.stop
                          @keyup.enter="addStandardBlockDiameter"
                        />
                        <button
                          @click.stop="addStandardBlockDiameter"
                          class="custom-dropdown__add-btn"
                          :disabled="!newStandardBlockDiameter || newStandardBlockDiameter <= 0"
                        >
                          +Add
                        </button>
                      </div>
                    </div>
                  </div>
              </template>
            </template>
            <template #position>
                <div class="probe-coords">
                  <div class="probe-coords__title">Work Coordinates</div>
                  <div v-for="axis in coordAxes" :key="axis" class="probe-coords__cell">
                    <span class="probe-coords__axis">{{ axis.toUpperCase() }}</span>
                    <span class="probe-coords__value">{{ formatCoord(appStore.status.workCoords[axis]) }}</span>
                  </div>
                </div>
            </template>
            <template #jog>
                <div class="probe-jog">
                  <StepControl
                    :current-step="jogStep"
                    :step-options="stepOptions"
                    :current-feed-rate="jogFeedRate"
                    @update:step="jogStep = $event"
                    @update:feedRate="jogFeedRate = $event"
                  />
                  <JogControls
                    :current-step="jogStep"
                    :feed-rate="jogFeedRate"
                    :disabled="isProbing"
                    custom-class="jog-controls-probe"
                    @center-click="handleCenterClick"
                  />
                </div>
            </template>
            <template #extras>
                <div class="probe-connection-test">
                  <label class="probe-label">Connection Test</label>
                  <label class="switch">
                    <input type="checkbox" v-model="requireConnectionTest" @change="handleConnectionTestToggle">
                    <span class="slider"></span>
                  </label>
                </div>
            </template>
          </component>
        </div>

        <footer class="probe-main__footer">
          <span v-if="startError" class="probe-main__error" role="alert">{{ startError }}</span>
          <button v-if="probeType === 'nczeroair'" type="button" class="probe-dialog__btn probe-dialog__btn--primary probe-main__calibrate" :disabled="isProbing" @click="ncZeroAirCalibrationOpen = true">Calibrate probe</button>
          <button @click="handleStartProbe" class="probe-dialog__btn probe-dialog__btn--primary" :disabled="isPrimaryActionDisabled">{{ primaryButtonLabel }}</button>
        </footer>
      </section>
    </div>
  </Dialog>
</template>

<script setup lang="ts">
import UnitInput from '@/components/UnitInput.vue';
import { ref, watch, computed, onMounted, onBeforeUnmount } from 'vue';
import type { Ref } from 'vue';
import Dialog from '../../components/Dialog.vue';
import SegmentedSlider from '../../components/SegmentedSlider.vue';
import AutoZeroAirPanel from './AutoZeroAirPanel.vue';
import BitZeroPanel from './BitZeroPanel.vue';
import Probe3dPanel from './Probe3dPanel.vue';
import StandardBlockPanel from './StandardBlockPanel.vue';
import AutoZeroTouchPanel from './AutoZeroTouchPanel.vue';
import ToolSetterPanel from './ToolSetterPanel.vue';
import ProbeStepper from './ProbeStepper.vue';
import StepControl from '../jog/StepControl.vue';
import JogControls from '../jog/JogControls.vue';
import { api } from '../../lib/api.js';
import { updateSettings } from '../../lib/settings-store.js';
import { startProbe as startProbeOperation, stopProbe } from './api';
import { ncZeroAirCalibrationOpen } from './nczeroair-calibration';
import { useAppStore } from '../../composables/use-app-store';
import {
  mmToInches, inchesToMm, mmPerMinToInPerMin, inPerMinToMmPerMin,
  getDistanceUnitLabel, getFeedRateUnitLabel,
} from '../../lib/units';

// Props
interface Props {
  show: boolean;
  isProbing: boolean;
  probeActive: boolean;
}

const props = defineProps<Props>();

// Emits
const emit = defineEmits<{
  (e: 'close'): void;
}>();

// Probe state
const probeType = ref<'3d-probe' | 'standard-block' | 'autozero-touch' | 'nczeroair' | 'bitzero' | 'tool-length-setter'>('autozero-touch');
// ncZeroAir Probe: in its centre hole (any bit, nothing to enter) or on its outside faces like a standard block.
const ncZeroAirMode = ref<'hole' | 'edge'>('hole');
// These tabs show the moving picture, with the position and the jog pad inside their panel.
const picturePanel = computed(() => ['nczeroair', 'bitzero', '3d-probe', 'standard-block', 'autozero-touch', 'tool-length-setter'].includes(probeType.value));
const picturePanelComponent = computed(() => (probeType.value === 'nczeroair' ? AutoZeroAirPanel
  : probeType.value === 'bitzero' ? BitZeroPanel
  : probeType.value === 'standard-block' ? StandardBlockPanel
  : probeType.value === 'autozero-touch' ? AutoZeroTouchPanel
  : probeType.value === 'tool-length-setter' ? ToolSetterPanel
  : Probe3dPanel));
// AutoZero Touch: Auto and Tip touch both walls of the pocket; a given diameter touches one.
const touchesBothWalls = computed(() => ['Auto', 'Tip'].includes(selectedBitDiameter.value));
const pictureMeasureOnly = false;

const probeTabs = [
  {
    id: 'nczeroair',
    label: 'AutoZeroAir',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="3" width="18" height="18" rx="2"/><circle cx="12" cy="12" r="5"/></svg>'
  },
  {
    id: '3d-probe',
    label: '3D Probe',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="8" y="2" width="8" height="8" rx="2"/><path d="M12 10v8"/><circle cx="12" cy="20" r="2"/></svg>'
  },
  {
    id: 'standard-block',
    label: 'Generic Block',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M3 9h12v12H3z"/><path d="M3 9l5-5h13v12l-6 5"/><path d="M15 9l6-5"/></svg>'
  },
  {
    id: 'autozero-touch',
    label: 'AutoZero Touch',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><rect x="3" y="13" width="18" height="7" rx="2"/><path d="M12 3v7"/><path d="M9 7l3 3 3-3"/></svg>'
  },
  {
    // Carbide 3D BitZero V2: a plate hooked on the corner, its bore over it.
    id: 'bitzero',
    label: 'BitZero',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M9 4h11v16H4V9"/><circle cx="6.5" cy="6.5" r="3.5"/></svg>'
  },
  {
    id: 'tool-length-setter',
    label: 'Tool Length Setter',
    icon: '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><path d="M12 2v8"/><path d="M9 7l3 3 3-3"/><rect x="7" y="13" width="10" height="4" rx="1"/><path d="M10 17v5h4v-5"/></svg>'
  }
] as const;
const activeTab = computed(() => probeTabs.find(tab => tab.id === probeType.value) ?? probeTabs[0]);
const ballPointDiameter = ref(2);
const zPlunge = ref(3);
const zOffset = ref(-0.1);
const probingAxis = ref('Z');
const selectedCorner = ref<string | null>(null);
const selectedSide = ref<string | null>(null);
const xDimension = ref(100);
const yDimension = ref(100);
const rapidMovement = ref(2000);
// AutoZero Touch plate size. Plates vary a little from the standard 5 / 45 mm,
// so the user can enter their own measured plate under Adjust. Millimetres.
const AZT_THICKNESS = 5;
const AZT_POCKET = 45;
const aztPlateThickness = ref(AZT_THICKNESS);
const aztPocketSize = ref(AZT_POCKET);
const plateOpen = ref(false);
const plateCustom = computed(() => aztPlateThickness.value !== AZT_THICKNESS || aztPocketSize.value !== AZT_POCKET);
const probeZFirst = ref(false);
// Center probes: both axes, or one when the part only leaves room to probe one way.
const centerAxes = ref('XY');
// Z-Plunge is the depth below the top after a Z probe (XYZ, or Center - Outer with
// Probe Z First); otherwise it is the drop from where the user started the probe.
const zPlungeBelowTop = computed(() => probingAxis.value === 'XYZ' || (probingAxis.value === 'Center - Outer' && probeZFirst.value));
const centerX = computed(() => centerAxes.value !== 'Y');
const centerY = computed(() => centerAxes.value !== 'X');
const appStore = useAppStore();
const jogStep = ref(appStore.unitsPreference.value === 'imperial' ? 0.1 : 1);
const jogFeedRate = ref(appStore.unitsPreference.value === 'imperial' ? 100 : 3000);
const requireConnectionTest = ref(false);
const connectionTestPassed = ref(false);
const zThickness = ref(15);
// Cache of the last-loaded zThickness per probe type. Lets the type
// watcher swap the input value without re-fetching from the settings
// store. Populated during initial settings load and kept in sync by
// handleZThicknessBlur.
const loadedZThickness = { standardBlock: 15, toolLengthSetter: 15 };
const xyThickness = ref(10);
const zProbeDistance = ref(3);
const edgeDistance = ref(10);
const retractDistance = ref(4);
const secondProbeDelay = ref(0.5);
const firstProbeFeedrate = ref(200);
const secondProbeFeedrate = ref(75);

// ── Unit display ────────────────────────────────────────────────────────
// Everything below the surface stays metric: these refs are what gets sent to
// the controller and written to settings, and they are always mm / mm-per-min.
// Only what the operator reads and types is converted, which is why each field
// is bound to a proxy rather than to the ref itself — the proxy converts on the
// way out and converts straight back on the way in, so an imperial session and
// a metric session persist byte-identical values.
const units = computed(() => appStore.unitsPreference.value as 'metric' | 'imperial');
const isImperial = computed(() => units.value === 'imperial');
const lengthUnit = computed(() => getDistanceUnitLabel(units.value));
const feedUnit = computed(() => getFeedRateUnitLabel(units.value));

/** Round for display only — never for the stored value. */
const showLength = (mm: number) => Number(mmToInches(mm).toFixed(4));
const showFeed = (mmPerMin: number) => Number(mmPerMinToInPerMin(mmPerMin).toFixed(2));

function lengthProxy(source: Ref<number>) {
  return computed<number>({
    get: () => (isImperial.value ? showLength(source.value) : source.value),
    set: (v) => {
      const n = typeof v === 'number' ? v : parseFloat(v as any);
      if (!Number.isFinite(n)) return;
      if (!isImperial.value) { source.value = n; return; }
      // Converting mm -> 4dp inches -> mm does not land back on the same
      // number: 15mm displays as 0.5906in, which is 15.00124mm. Writing that
      // back would let a stored value drift every time an imperial user so much
      // as touched the field. If the displayed number has not actually changed,
      // the underlying value has not either — leave it exactly as it was, and
      // only convert when the operator really typed something new.
      if (showLength(source.value) === n) return;
      source.value = inchesToMm(n);
    },
  });
}

function feedProxy(source: Ref<number>) {
  return computed<number>({
    get: () => (isImperial.value ? showFeed(source.value) : source.value),
    set: (v) => {
      const n = typeof v === 'number' ? v : parseFloat(v as any);
      if (!Number.isFinite(n)) return;
      if (!isImperial.value) { source.value = n; return; }
      if (showFeed(source.value) === n) return;   // see lengthProxy
      source.value = inPerMinToMmPerMin(n);
    },
  });
}

/** Input attributes in the displayed unit. Imperial needs a finer step. */
const lengthStep = computed(() => (isImperial.value ? '0.001' : '0.1'));
// The − / + fields step 1 mm (Z-Offset: 0.1 mm), or in inches the round amount closest to that.
const touchStep = computed(() => (isImperial.value ? 0.005 : 0.1));
const touchStepCoarse = computed(() => (isImperial.value ? 0.05 : 1));
const fineLengthStep = computed(() => (isImperial.value ? '0.0005' : '0.01'));
const feedStep = computed(() => (isImperial.value ? '5' : '100'));
const lim = (mm: number) => (isImperial.value ? showLength(mm) : mm);
const feedLim = (mmPerMin: number) => (isImperial.value ? showFeed(mmPerMin) : mmPerMin);

/** Range text for validation messages, in whatever unit is on screen. */
const lengthRange = (minMm: number, maxMm: number) =>
  isImperial.value
    ? `${showLength(minMm)} and ${showLength(maxMm)}in`
    : `${minMm} and ${maxMm}mm`;
const feedRange = (minMm: number, maxMm: number) =>
  isImperial.value
    ? `${showFeed(minMm)} and ${showFeed(maxMm)} in/min`
    : `${minMm} and ${maxMm} mm/min`;

const ballPointDiameterInput = lengthProxy(ballPointDiameter);
const zPlungeInput = lengthProxy(zPlunge);
const zOffsetInput = lengthProxy(zOffset);
const xDimensionInput = lengthProxy(xDimension);
const yDimensionInput = lengthProxy(yDimension);
const zThicknessInput = lengthProxy(zThickness);
const xyThicknessInput = lengthProxy(xyThickness);
const zProbeDistanceInput = lengthProxy(zProbeDistance);
const edgeDistanceInput = lengthProxy(edgeDistance);
const retractDistanceInput = lengthProxy(retractDistance);
const firstProbeFeedrateInput = feedProxy(firstProbeFeedrate);
const secondProbeFeedrateInput = feedProxy(secondProbeFeedrate);
const rapidMovementInput = feedProxy(rapidMovement);
const aztPlateThicknessInput = lengthProxy(aztPlateThickness);
const aztPocketSizeInput = lengthProxy(aztPocketSize);
/** Plate sizes are measured with calipers: hundredths of a mm, thousandths of an inch. */
const fineTouchStep = computed(() => (isImperial.value ? 0.001 : 0.01));
const plateShown = (mm: number) => (isImperial.value ? showLength(mm).toFixed(3) : mm.toFixed(2));

/** Bit diameters are stored in mm; the picker shows them converted. */
const formatDiameter = (mm: number) =>
  isImperial.value ? `${showLength(mm)}"` : `${mm}mm`;

const coordAxes = ['x', 'y', 'z'] as const;
const formatCoord = (mm: number) => (isImperial.value ? mmToInches(mm).toFixed(4) : mm.toFixed(3));

/** The hole or part size the last Center probe measured (mm), for the axis it ran. */
const measuredSize = ref<{ axis: string; x: number | null; y: number | null } | null>(null);
// Why the server refused to start or stopped the probe; shown beside Start.
const startError = ref('');


// AutoZero Touch probe state
const selectedBitDiameter = ref<string>('Auto');
const customBitDiameters = ref<number[]>([2, 3.175, 6.35, 9.525, 12]);
const newCustomDiameter = ref<number | null>(null);
const dropdownOpen = ref(false);

// Standard Block probe state
const selectedStandardBlockBitDiameter = ref<string>('6.35');
const standardBlockBitDiameters = ref<number[]>([3.175, 5, 6.35]);
const newStandardBlockDiameter = ref<number | null>(null);
const standardBlockDropdownOpen = ref(false);

// "Current Tool": the diameter of the tool in the spindle, from the Tool
// Library. Offered (and picked by default) only when a tool changer tracks the
// tool and its library entry (the 3D probe included) has a diameter. Never saved as the choice: the
// saved diameter is what to fall back to when there is no such tool.
const CURRENT_TOOL = 'Current';
const toolChangerSource = ref('');
const activeTools = ref<any[]>([]);
const savedBitDiameter = ref<string>('Auto');
const savedStandardBlockBitDiameter = ref<string>('6.35');
const currentToolDiameter = computed<number | null>(() => {
  const n = Number(appStore.status.tool) || 0;
  if (!toolChangerSource.value.trim() || n <= 0) return null;
  const tool = activeTools.value.find((tl: any) => tl.toolId === n);
  return tool && tool.diameter > 0 ? tool.diameter : null;
});
const currentToolLabel = computed(() =>
  currentToolDiameter.value === null ? '' : `Current Tool T${Number(appStore.status.tool) || 0} (${formatDiameter(currentToolDiameter.value)})`);
// Current Tool is only the default. Once another diameter is picked the
// dialog keeps that pick, until Current Tool is chosen again.
const followCurrentTool = ref(true);
const followCurrentToolBlock = ref(true);
const useCurrentToolDiameter = () => {
  if (currentToolDiameter.value === null) return;
  if (followCurrentTool.value) selectedBitDiameter.value = CURRENT_TOOL;
  if (followCurrentToolBlock.value) selectedStandardBlockBitDiameter.value = CURRENT_TOOL;
};
watch(currentToolDiameter, (diameter, previous) => {
  if (diameter !== null) {
    if (previous === null) useCurrentToolDiameter();
    return;
  }
  if (selectedBitDiameter.value === CURRENT_TOOL) selectedBitDiameter.value = savedBitDiameter.value;
  if (selectedStandardBlockBitDiameter.value === CURRENT_TOOL) selectedStandardBlockBitDiameter.value = savedStandardBlockBitDiameter.value;
});
const resolveBitDiameter = (value: string) =>
  value === CURRENT_TOOL && currentToolDiameter.value !== null ? String(currentToolDiameter.value) : value;
let offToolsUpdated: (() => void) | undefined;
onMounted(async () => {
  try {
    const res = await fetch(`${api.baseUrl}/api/tools/active`);
    if (res.ok) activeTools.value = await res.json();
  } catch { /* no Current Tool option */ }
  offToolsUpdated = api.on('tools-updated', (tools: any) => {
    if (Array.isArray(tools)) activeTools.value = tools;
  });
});
onBeforeUnmount(() => offToolsUpdated?.());
watch(ncZeroAirMode, async (value) => {
  if (isInitialLoad) return;
  try {
    await updateSettings({ probe: { nczeroair: { mode: value } } });
  } catch (error) {
    console.error('[ProbeDialog] Failed to save ncZeroAir mode', JSON.stringify({ error: error.message }));
  }
});

// Validation errors
const errors = ref({
  ballPointDiameter: '',
  zPlunge: '',
  zOffset: '',
  zThickness: '',
  xyThickness: '',
  zProbeDistance: '',
  edgeDistance: '',
  retractDistance: '',
  secondProbeDelay: '',
  firstProbeFeedrate: '',
  secondProbeFeedrate: '',
  rapidMovement: '',
  aztPlateThickness: '',
  aztPocketSize: '',
  xDimension: '',
  yDimension: ''
});

// Track original values for change detection
const originalValues = ref({
  ballPointDiameter: 2,
  zPlunge: 3,
  zOffset: -0.1,
  xDimension: 100,
  yDimension: 100,
  rapidMovement: 2000
});

// Flag to prevent saving during initial load
let isInitialLoad = true;

// Flag to track when settings are loaded (prevents race condition on initial render)
const settingsLoaded = ref(false);

// App store state
const normalizedSenderStatus = computed(() => (appStore.senderStatus.value || '').toLowerCase());
const isAlarmState = computed(() => normalizedSenderStatus.value === 'alarm');

// Step options - always in mm (StepControl handles display conversion)
const stepOptions = computed(() => {
  return [0.1, 1, 10]; // mm - StepControl will convert to imperial for display
});

// Computed property to check if there are any validation errors
const hasValidationErrors = computed(() => {
  return Object.values(errors.value).some(error => error !== '');
});

const primaryButtonLabel = computed(() => (isAlarmState.value ? 'Unlock' : 'Start Probe'));
const isPrimaryActionDisabled = computed(() => {
  if (isAlarmState.value) {
    return false;
  }

  return props.isProbing || hasValidationErrors.value || (requireConnectionTest.value && !connectionTestPassed.value) || (['X', 'Y'].includes(probingAxis.value) && !selectedSide.value);
});

// Validation functions
const validateBallPointDiameter = () => {
  if (ballPointDiameter.value <= 0) {
    errors.value.ballPointDiameter = 'Must be a positive number';
  } else {
    errors.value.ballPointDiameter = '';
  }
};

const validateZPlunge = () => {
  if (zPlunge.value < 1 || zPlunge.value > 15) {
    errors.value.zPlunge = `Must be between ${lengthRange(1, 15)}`;
  } else {
    errors.value.zPlunge = '';
  }
};

const validateZOffset = () => {
  if (isNaN(zOffset.value)) {
    errors.value.zOffset = 'Must be a valid number';
  } else if (zOffset.value < -10 || zOffset.value > 10) {
    errors.value.zOffset = `Must be between ${lengthRange(-10, 10)}`;
  } else {
    errors.value.zOffset = '';
  }
};

const validateZThickness = () => {
  if (zThickness.value < 1 || zThickness.value > 80) {
    errors.value.zThickness = `Must be between ${lengthRange(1, 80)}`;
  } else {
    errors.value.zThickness = '';
  }
};

const validateXYThickness = () => {
  if (xyThickness.value < 1 || xyThickness.value > 100) {
    errors.value.xyThickness = `Must be between ${lengthRange(1, 100)}`;
  } else {
    errors.value.xyThickness = '';
  }
};

const validateZProbeDistance = () => {
  if (zProbeDistance.value < 1 || zProbeDistance.value > 30) {
    errors.value.zProbeDistance = `Must be between ${lengthRange(1, 30)}`;
  } else {
    errors.value.zProbeDistance = '';
  }
};

const validateEdgeDistance = () => {
  if (edgeDistance.value < 1 || edgeDistance.value > 100) {
    errors.value.edgeDistance = `Must be between ${lengthRange(1, 100)}`;
  } else {
    errors.value.edgeDistance = '';
  }
};

const validateRetractDistance = () => {
  errors.value.retractDistance = retractDistance.value >= 0.1 && retractDistance.value <= 20 ? '' : `Must be between ${lengthRange(0.1, 20)}`;
};

const validateSecondProbeDelay = () => {
  errors.value.secondProbeDelay = secondProbeDelay.value >= 0 && secondProbeDelay.value <= 5 ? '' : 'Must be between 0 and 5 s';
};

const validateFirstProbeFeedrate = () => {
  errors.value.firstProbeFeedrate = firstProbeFeedrate.value >= 1 && firstProbeFeedrate.value <= 5000 ? '' : `Must be between ${feedRange(1, 5000)}`;
};

const validateSecondProbeFeedrate = () => {
  errors.value.secondProbeFeedrate = secondProbeFeedrate.value >= 1 && secondProbeFeedrate.value <= 1000 ? '' : `Must be between ${feedRange(1, 1000)}`;
};

const saveToolLengthSetterSetting = async (key: string, value: number, error: string) => {
  if (error) return;
  try {
    await updateSettings({ probe: { 'tool-length-setter': { [key]: value } } });
  } catch (error) {
    console.error('[ProbeDialog] Failed to save tool length setter setting', JSON.stringify({ key, error: error.message }));
  }
};

const validatePlateSize = () => {
  const t1 = aztPlateThickness.value, p1 = aztPocketSize.value;
  errors.value.aztPlateThickness = t1 >= 1 && t1 <= 10 ? '' : `Must be between ${lengthRange(1, 10)}`;
  errors.value.aztPocketSize = p1 >= 40 && p1 <= 50 ? '' : `Must be between ${lengthRange(40, 50)}`;
};

const savePlateSize = async () => {
  validatePlateSize();
  if (errors.value.aztPlateThickness || errors.value.aztPocketSize) return;
  try {
    await updateSettings({ probe: { 'autozero-touch': {
      plateThickness: aztPlateThickness.value, pocketSize: aztPocketSize.value } } });
  } catch (error: any) {
    console.error('[ProbeDialog] Failed to save AutoZero Touch plate size', JSON.stringify({ error: error?.message }));
  }
};

const resetPlateSize = () => {
  aztPlateThickness.value = AZT_THICKNESS;
  aztPocketSize.value = AZT_POCKET;
  void savePlateSize();
};

const validateRapidMovement = () => {
  if (rapidMovement.value < 1000 || rapidMovement.value > 5000) {
    errors.value.rapidMovement = `Must be between ${feedRange(1000, 5000)}`;
  } else {
    errors.value.rapidMovement = '';
  }
};

const validateXDimension = () => {
  if (xDimension.value < 3 || xDimension.value > 1000) {
    errors.value.xDimension = `Must be between ${lengthRange(3, 1000)}`;
  } else {
    errors.value.xDimension = '';
  }
};

const validateYDimension = () => {
  if (yDimension.value < 3 || yDimension.value > 1000) {
    errors.value.yDimension = `Must be between ${lengthRange(3, 1000)}`;
  } else {
    errors.value.yDimension = '';
  }
};

// Blur handlers for probe input fields
const handleBallPointDiameterBlur = async () => {
  validateBallPointDiameter();
  if (!errors.value.ballPointDiameter && ballPointDiameter.value !== originalValues.value.ballPointDiameter) {
    try {
      await updateSettings({ probe: { '3d-probe': { ballPointDiameter: ballPointDiameter.value } } });
      originalValues.value.ballPointDiameter = ballPointDiameter.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save ball point diameter setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleZPlungeBlur = async () => {
  validateZPlunge();
  if (!errors.value.zPlunge && zPlunge.value !== originalValues.value.zPlunge) {
    try {
      await updateSettings({ probe: { '3d-probe': { zPlunge: zPlunge.value } } });
      originalValues.value.zPlunge = zPlunge.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save Z plunge setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleZOffsetBlur = async () => {
  validateZOffset();
  if (!errors.value.zOffset && zOffset.value !== originalValues.value.zOffset) {
    try {
      await updateSettings({ probe: { '3d-probe': { zOffset: zOffset.value } } });
      originalValues.value.zOffset = zOffset.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save Z offset setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleXDimensionBlur = async () => {
  validateXDimension();
  if (!errors.value.xDimension && xDimension.value !== originalValues.value.xDimension) {
    try {
      await updateSettings({ probe: { '3d-probe': { xDimension: xDimension.value } } });
      originalValues.value.xDimension = xDimension.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save X dimension setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleYDimensionBlur = async () => {
  validateYDimension();
  if (!errors.value.yDimension && yDimension.value !== originalValues.value.yDimension) {
    try {
      await updateSettings({ probe: { '3d-probe': { yDimension: yDimension.value } } });
      originalValues.value.yDimension = yDimension.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save Y dimension setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleRapidMovementBlur = async () => {
  validateRapidMovement();
  if (!errors.value.rapidMovement && rapidMovement.value !== originalValues.value.rapidMovement) {
    try {
      const settings: any = { probe: {} };
      if (probeType.value === '3d-probe') {
        settings.probe['3d-probe'] = { rapidMovement: rapidMovement.value };
      } else if (probeType.value === 'standard-block') {
        settings.probe['standard-block'] = { rapidMovement: rapidMovement.value };
      } else if (probeType.value === 'autozero-touch') {
        settings.probe['autozero-touch'] = { rapidMovement: rapidMovement.value };
      }
      await updateSettings(settings);
      originalValues.value.rapidMovement = rapidMovement.value;
    } catch (error) {
      console.error('[ProbeDialog] Failed to save rapid movement setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleProbeZFirstToggle = async () => {
  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { '3d-probe': { probeZFirst: probeZFirst.value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save probe Z first setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleZThicknessBlur = async () => {
  validateZThickness();
  if (!errors.value.zThickness) {
    try {
      // Store per-probe-type so the Tool Length Setter height and the
      // Standard Block Z Thickness stay independent — same variable in
      // the UI but different physical measurements.
      const key = probeType.value === 'tool-length-setter'
        ? 'tool-length-setter'
        : 'standard-block';
      await updateSettings({ probe: { [key]: { zThickness: zThickness.value } } });
      // Keep the type-swap cache aligned with the just-saved value.
      if (key === 'tool-length-setter') {
        loadedZThickness.toolLengthSetter = zThickness.value;
      } else {
        loadedZThickness.standardBlock = zThickness.value;
      }
    } catch (error) {
      console.error('[ProbeDialog] Failed to save Z thickness setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleXYThicknessBlur = async () => {
  validateXYThickness();
  if (!errors.value.xyThickness) {
    try {
      await updateSettings({ probe: { 'standard-block': { xyThickness: xyThickness.value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save XY thickness setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleZProbeDistanceBlur = async () => {
  validateZProbeDistance();
  if (!errors.value.zProbeDistance) {
    try {
      await updateSettings({ probe: { 'standard-block': { zProbeDistance: zProbeDistance.value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save Z probe distance setting', JSON.stringify({ error: error.message }));
    }
  }
};

const handleEdgeDistanceBlur = async () => {
  validateEdgeDistance();
  if (!errors.value.edgeDistance) {
    try {
      await updateSettings({ probe: { 'standard-block': { edgeDistance: edgeDistance.value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save edge distance setting', JSON.stringify({ error: error.message }));
    }
  }
};

const isSideValidForAxis = (axis: string, side: string | null) => {
  if (!side) return false;
  if (axis === 'X') {
    return side === 'Left' || side === 'Right';
  }
  if (axis === 'Y') {
    return side === 'Front' || side === 'Back';
  }
  return false;
};

const applyAutoZeroSideDefault = (axis: string) => {
  const supportsSides = axis === 'X' || axis === 'Y';
  if (!supportsSides) {
    selectedSide.value = null;
    return;
  }

  const shouldDefaultLeftFront = ['autozero-touch', '3d-probe', 'nczeroair', 'bitzero', 'standard-block'].includes(probeType.value);
  if (!shouldDefaultLeftFront) {
    selectedSide.value = null;
    return;
  }

  const defaultSide = axis === 'X' ? 'Left' : 'Front';

  if (!selectedSide.value) {
    selectedSide.value = defaultSide;
    return;
  }

  if (!isSideValidForAxis(axis, selectedSide.value)) {
    selectedSide.value = defaultSide;
  }
};

const applyCornerDefault = (axis: string) => {
  if (['XYZ', 'XY'].includes(axis) && !selectedCorner.value) {
    selectedCorner.value = 'BottomLeft';
  }
};

// Watchers for probe settings
watch(() => probeType.value, async (value) => {
  // Check if current probing axis is available for the new probe type
  if (['standard-block', 'nczeroair'].includes(value) && ['Center - Inner', 'Center - Outer'].includes(probingAxis.value)) {
    probingAxis.value = 'XYZ';
  }
  // BitZero: the bore for XY, the plate for Z, a flat side for X or Y.
  if (value === 'bitzero' && !['XYZ', 'XY', 'Z', 'X', 'Y'].includes(probingAxis.value)) {
    probingAxis.value = 'XYZ';
  }
  // Tool Length Setter only supports Z — no other axis makes sense for a
  // touchoff to a fixed vertical setter.
  if (value === 'tool-length-setter') {
    probingAxis.value = 'Z';
  }
  // Swap the zThickness input between namespaces so the two probe types
  // display and edit their own values.
  if (value === 'tool-length-setter') {
    zThickness.value = loadedZThickness.toolLengthSetter;
  } else if (value === 'standard-block') {
    zThickness.value = loadedZThickness.standardBlock;
  }

  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { type: value, typeInitialized: true } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save probe type setting', JSON.stringify({ error: error.message }));
    }
  }

  applyAutoZeroSideDefault(probingAxis.value);
  applyCornerDefault(probingAxis.value);
});

watch(() => probingAxis.value, async (value) => {
  // Reset side selection when switching probing axis
  applyAutoZeroSideDefault(value);
  applyCornerDefault(value);

  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { probingAxis: value } }, { broadcast: false });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save probing axis setting', JSON.stringify({ error: error.message }));
    }
  }
});

watch(() => selectedCorner.value, async (value) => {
  if (!isInitialLoad) {
    // Only save corner selection for XYZ/XY modes (not for X/Y modes which use sides)
    if (value && !['Left', 'Right'].includes(value)) {
      try {
        await updateSettings({ probe: { selectedCorner: value } });
      } catch (error) {
        console.error('[ProbeDialog] Failed to save selected corner setting', JSON.stringify({ error: error.message }));
      }
    }
  }
});

watch(() => selectedSide.value, async (value) => {
  if (!isInitialLoad && value && (probingAxis.value === 'X' || probingAxis.value === 'Y')) {
    const settingKey = probingAxis.value === 'X' ? 'selectedXSide' : 'selectedYSide';
    try {
      await updateSettings({ probe: { [settingKey]: value } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save selected side setting', JSON.stringify({ error: error.message }));
    }
  }
});

const loadSideForAxis = async (axis: string) => {
  if (axis === 'X' || axis === 'Y') {
    try {
      const settings = await api.getSettings();
      const settingKey = axis === 'X' ? 'selectedXSide' : 'selectedYSide';
      const persistedSide = settings?.probe?.[settingKey];
      const defaultSide = axis === 'X' ? 'Left' : 'Front';

      selectedSide.value = persistedSide || defaultSide;
    } catch (error) {
      selectedSide.value = axis === 'X' ? 'Left' : 'Front';
    }
  }
};

watch(() => probingAxis.value, (newAxis) => {
  loadSideForAxis(newAxis);
});

watch(() => probeType.value, () => {
  if (probingAxis.value === 'X' || probingAxis.value === 'Y') {
    setTimeout(async () => {
      await loadSideForAxis(probingAxis.value);
    }, 100);
  }
});

watch(() => centerAxes.value, async (value) => {
  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { '3d-probe': { centerAxes: value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save centerAxes setting', JSON.stringify({ error: error.message }));
    }
  }
});

watch(() => probeZFirst.value, async (value) => {
  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { '3d-probe': { probeZFirst: value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save probeZFirst setting', JSON.stringify({ error: error.message }));
    }
  }
});

watch(() => selectedBitDiameter.value, async (value) => {
  if (value === CURRENT_TOOL) return;
  savedBitDiameter.value = value;
  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { selectedBitDiameter: value } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save selected bit diameter setting', JSON.stringify({ error: error.message }));
    }
  }
});

watch(() => selectedStandardBlockBitDiameter.value, async (value) => {
  if (value === CURRENT_TOOL) return;
  savedStandardBlockBitDiameter.value = value;
  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { 'standard-block': { selectedBitDiameter: value } } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save standard block selected bit diameter setting', JSON.stringify({ error: error.message }));
    }
  }
});

// Reset all transient state
const resetTransientState = () => {
  // Reset dropdown states
  dropdownOpen.value = false;
  standardBlockDropdownOpen.value = false;
  newCustomDiameter.value = null;
  newStandardBlockDiameter.value = null;

  // Reset validation errors
  errors.value = {
    ballPointDiameter: '',
    zPlunge: '',
    zOffset: '',
    zThickness: '',
    xyThickness: '',
    zProbeDistance: '',
    edgeDistance: '',
    retractDistance: '',
    secondProbeDelay: '',
    firstProbeFeedrate: '',
    secondProbeFeedrate: '',
    rapidMovement: '',
    aztPlateThickness: '',
    aztPocketSize: '',
    xDimension: '',
    yDimension: ''
  };

  // Reset connection test state
  connectionTestPassed.value = false;
};

// Load settings when dialog opens
watch(() => props.show, async (isShown) => {
  if (isShown) {
    isInitialLoad = true;
    settingsLoaded.value = false;

    // Reset transient state first
    resetTransientState();

    try {
      const settings = await api.getSettings();
      if (settings) {
        toolChangerSource.value = typeof settings.tool?.source === 'string' ? settings.tool.source : '';
        if (settings.probe?.type) {
          probeType.value = settings.probe.type;
        }
        if (settings.probe?.probingAxis) {
          probingAxis.value = settings.probe.probingAxis;
        }
        if (settings.probe?.selectedCorner) {
          selectedCorner.value = settings.probe.selectedCorner;
        }
        const shouldDefaultProbeType = settings.probe?.typeInitialized !== true && settings.probe?.type === '3d-probe';
        if (shouldDefaultProbeType) {
          probeType.value = 'autozero-touch';
        }
        if (typeof settings.probe?.['3d-probe']?.ballPointDiameter === 'number') {
          ballPointDiameter.value = settings.probe['3d-probe'].ballPointDiameter;
          originalValues.value.ballPointDiameter = settings.probe['3d-probe'].ballPointDiameter;
        }
        if (typeof settings.probe?.['3d-probe']?.zPlunge === 'number') {
          zPlunge.value = settings.probe['3d-probe'].zPlunge;
          originalValues.value.zPlunge = settings.probe['3d-probe'].zPlunge;
        }
        if (typeof settings.probe?.['3d-probe']?.zOffset === 'number') {
          zOffset.value = settings.probe['3d-probe'].zOffset;
          originalValues.value.zOffset = settings.probe['3d-probe'].zOffset;
        }
        if (typeof settings.probe?.['3d-probe']?.xDimension === 'number') {
          xDimension.value = settings.probe['3d-probe'].xDimension;
          originalValues.value.xDimension = settings.probe['3d-probe'].xDimension;
        }
        if (typeof settings.probe?.['3d-probe']?.yDimension === 'number') {
          yDimension.value = settings.probe['3d-probe'].yDimension;
          originalValues.value.yDimension = settings.probe['3d-probe'].yDimension;
        }
        if (typeof settings.probe?.['3d-probe']?.rapidMovement === 'number') {
          rapidMovement.value = settings.probe['3d-probe'].rapidMovement;
          originalValues.value.rapidMovement = settings.probe['3d-probe'].rapidMovement;
        }
        if (['XY', 'X', 'Y'].includes(settings.probe?.['3d-probe']?.centerAxes)) {
          centerAxes.value = settings.probe['3d-probe'].centerAxes;
        }
        if (typeof settings.probe?.['3d-probe']?.probeZFirst === 'boolean') {
          probeZFirst.value = settings.probe['3d-probe'].probeZFirst;
        }
        if (typeof settings.probe?.requireConnectionTest === 'boolean') {
          requireConnectionTest.value = settings.probe.requireConnectionTest;
        }
        if (typeof settings.probe?.['standard-block']?.zThickness === 'number') {
          zThickness.value = settings.probe['standard-block'].zThickness;
        }
        // Tool Length Setter reuses the zThickness input but keeps its own
        // value. If the user is on this type at load, that wins over the
        // standard-block one just applied above.
        if (probeType.value === 'tool-length-setter'
            && typeof settings.probe?.['tool-length-setter']?.zThickness === 'number') {
          zThickness.value = settings.probe['tool-length-setter'].zThickness;
        }
        // Cache both so the watcher can swap between them without re-fetch.
        loadedZThickness.standardBlock = typeof settings.probe?.['standard-block']?.zThickness === 'number'
          ? settings.probe['standard-block'].zThickness
          : loadedZThickness.standardBlock;
        loadedZThickness.toolLengthSetter = typeof settings.probe?.['tool-length-setter']?.zThickness === 'number'
          ? settings.probe['tool-length-setter'].zThickness
          : loadedZThickness.toolLengthSetter;
        if (typeof settings.probe?.['tool-length-setter']?.retractDistance === 'number') {
          retractDistance.value = settings.probe['tool-length-setter'].retractDistance;
        }
        if (typeof settings.probe?.['tool-length-setter']?.secondProbeDelay === 'number') {
          secondProbeDelay.value = settings.probe['tool-length-setter'].secondProbeDelay;
        }
        if (typeof settings.probe?.['tool-length-setter']?.firstProbeFeedrate === 'number') {
          firstProbeFeedrate.value = settings.probe['tool-length-setter'].firstProbeFeedrate;
        }
        if (typeof settings.probe?.['tool-length-setter']?.secondProbeFeedrate === 'number') {
          secondProbeFeedrate.value = settings.probe['tool-length-setter'].secondProbeFeedrate;
        }
        if (typeof settings.probe?.['standard-block']?.xyThickness === 'number') {
          xyThickness.value = settings.probe['standard-block'].xyThickness;
        }
        if (typeof settings.probe?.['standard-block']?.zProbeDistance === 'number') {
          zProbeDistance.value = settings.probe['standard-block'].zProbeDistance;
        }
        edgeDistance.value = typeof settings.probe?.['standard-block']?.edgeDistance === 'number'
          ? settings.probe['standard-block'].edgeDistance
          : xyThickness.value;
        if (typeof settings.probe?.['standard-block']?.rapidMovement === 'number') {
          rapidMovement.value = settings.probe['standard-block'].rapidMovement;
          originalValues.value.rapidMovement = settings.probe['standard-block'].rapidMovement;
        }
        if (typeof settings.probe?.['autozero-touch']?.plateThickness === 'number') {
          aztPlateThickness.value = settings.probe['autozero-touch'].plateThickness;
        }
        if (typeof settings.probe?.['autozero-touch']?.pocketSize === 'number') {
          aztPocketSize.value = settings.probe['autozero-touch'].pocketSize;
        }
        if (typeof settings.probe?.['autozero-touch']?.rapidMovement === 'number') {
          rapidMovement.value = settings.probe['autozero-touch'].rapidMovement;
          originalValues.value.rapidMovement = settings.probe['autozero-touch'].rapidMovement;
        }
        ncZeroAirMode.value = settings.probe?.nczeroair?.mode === 'edge' ? 'edge' : 'hole';
        if (settings.probe?.selectedBitDiameter) {
          selectedBitDiameter.value = settings.probe.selectedBitDiameter;
          savedBitDiameter.value = settings.probe.selectedBitDiameter;
        }
        followCurrentTool.value = settings.probe?.followCurrentTool !== false;
        followCurrentToolBlock.value = settings.probe?.['standard-block']?.followCurrentTool !== false;
        if (Array.isArray(settings.probe?.bitDiameters)) {
          customBitDiameters.value = settings.probe.bitDiameters;
        }
        if (settings.probe?.['standard-block']?.selectedBitDiameter) {
          selectedStandardBlockBitDiameter.value = settings.probe['standard-block'].selectedBitDiameter;
          savedStandardBlockBitDiameter.value = settings.probe['standard-block'].selectedBitDiameter;
        }
        if (Array.isArray(settings.probe?.['standard-block']?.bitDiameters)) {
          standardBlockBitDiameters.value = settings.probe['standard-block'].bitDiameters;
        }
      }
    } catch (error) {
      console.error('[ProbeDialog] Failed to reload settings', JSON.stringify({ error: error.message }));
    }

    useCurrentToolDiameter();

    // Settings are now loaded, allow visualizer to render
    settingsLoaded.value = true;

    applyCornerDefault(probingAxis.value);

    // Allow watchers to save after initial load
    setTimeout(() => {
      isInitialLoad = false;
    }, 100);
  } else {
    // Reset when dialog closes
    settingsLoaded.value = false;
  }
});

// Watch for probe active state to detect connection test
watch(() => props.probeActive, (isActive) => {
  if (requireConnectionTest.value && isActive && !connectionTestPassed.value) {
    connectionTestPassed.value = true;
  }
});

// Initialize jogStep to match current units on mount
onMounted(() => {
  const currentStepOptions = stepOptions.value;
  if (!currentStepOptions.includes(jogStep.value)) {
    // Default to middle option
    jogStep.value = currentStepOptions[Math.floor(currentStepOptions.length / 2)];
  }
});

// Watch for units preference changes and adjust jog step
watch(() => appStore.unitsPreference.value, (newUnits) => {
  const isImperial = newUnits === 'imperial';
  jogStep.value = isImperial ? 0.1 : 1;
  jogFeedRate.value = isImperial ? 100 : 3000;
});

// Handler for connection test toggle
const handleConnectionTestToggle = async () => {
  connectionTestPassed.value = false;

  if (!isInitialLoad) {
    try {
      await updateSettings({ probe: { requireConnectionTest: requireConnectionTest.value } });
    } catch (error) {
      console.error('[ProbeDialog] Failed to save connection test setting', error);
    }
  }
};

// Dialog functions
const handleClose = () => {
  emit('close');
};

const handleCenterClick = async () => {
  if (props.isProbing) {
    try {
      await stopProbe();
    } catch (error) {
      console.error('[ProbeDialog] Failed to stop probe:', error);
    }
  }
};

// AutoZero Touch functions
const toggleDropdown = () => {
  if (!props.isProbing) {
    dropdownOpen.value = !dropdownOpen.value;
  }
};

const selectDiameter = (value: string) => {
  selectedBitDiameter.value = value;
  followCurrentTool.value = value === CURRENT_TOOL;
  updateSettings({ probe: { followCurrentTool: followCurrentTool.value } }).catch(() => {});
  dropdownOpen.value = false;
};

const getDisplayValue = () => {
  if (selectedBitDiameter.value === CURRENT_TOOL) {
    return currentToolLabel.value;
  }
  if (selectedBitDiameter.value === 'Auto' || selectedBitDiameter.value === 'Tip') {
    return selectedBitDiameter.value;
  }
  return formatDiameter(Number(selectedBitDiameter.value));
};

const handleClickOutside = (event: MouseEvent) => {
  const target = event.target as HTMLElement;
  if (!target.closest('.custom-dropdown')) {
    dropdownOpen.value = false;
  }
};

const handleProbeStartShortcut = () => {
  if (props.show && !isPrimaryActionDisabled.value) {
    handleStartProbe();
  }
};

onMounted(() => {
  document.addEventListener('click', handleClickOutside);
  window.addEventListener('probe-start-shortcut', handleProbeStartShortcut);
});

onBeforeUnmount(() => {
  document.removeEventListener('click', handleClickOutside);
  window.removeEventListener('probe-start-shortcut', handleProbeStartShortcut);
});

const addCustomDiameter = async () => {
  // Typed in whatever unit is on screen; the list itself is always mm.
  if (newCustomDiameter.value && newCustomDiameter.value > 0) {
    newCustomDiameter.value = isImperial.value
      ? Number(inchesToMm(newCustomDiameter.value).toFixed(4))
      : newCustomDiameter.value;
    if (!customBitDiameters.value.includes(newCustomDiameter.value)) {
      customBitDiameters.value.push(newCustomDiameter.value);
      customBitDiameters.value.sort((a, b) => a - b);

      if (!isInitialLoad) {
        try {
          await updateSettings({ probe: { bitDiameters: customBitDiameters.value } });
        } catch (error) {
          console.error('[ProbeDialog] Failed to save bit diameters', JSON.stringify({ error: error.message }));
        }
      }
    }
    newCustomDiameter.value = null;
  }
};

const removeCustomDiameter = async (diameter: number) => {
  const index = customBitDiameters.value.indexOf(diameter);
  if (index > -1) {
    customBitDiameters.value.splice(index, 1);

    if (selectedBitDiameter.value === diameter.toString()) {
      selectedBitDiameter.value = 'Auto';
    }
    if (savedBitDiameter.value === diameter.toString()) savedBitDiameter.value = 'Auto';

    if (!isInitialLoad) {
      try {
        await updateSettings({
          probe: {
            bitDiameters: customBitDiameters.value,
            selectedBitDiameter: savedBitDiameter.value
          }
        });
      } catch (error) {
        console.error('[ProbeDialog] Failed to save bit diameters', JSON.stringify({ error: error.message }));
      }
    }
  }
};

// Standard Block functions
const toggleStandardBlockDropdown = () => {
  if (!props.isProbing) {
    standardBlockDropdownOpen.value = !standardBlockDropdownOpen.value;
  }
};

const selectStandardBlockDiameter = (value: string) => {
  selectedStandardBlockBitDiameter.value = value;
  followCurrentToolBlock.value = value === CURRENT_TOOL;
  updateSettings({ probe: { 'standard-block': { followCurrentTool: followCurrentToolBlock.value } } }).catch(() => {});
  standardBlockDropdownOpen.value = false;
};

const getStandardBlockDisplayValue = () => {
  if (selectedStandardBlockBitDiameter.value === CURRENT_TOOL) {
    return currentToolLabel.value;
  }
  return formatDiameter(Number(selectedStandardBlockBitDiameter.value));
};

const addStandardBlockDiameter = async () => {
  // Typed in whatever unit is on screen; the list itself is always mm.
  if (newStandardBlockDiameter.value && newStandardBlockDiameter.value > 0) {
    newStandardBlockDiameter.value = isImperial.value
      ? Number(inchesToMm(newStandardBlockDiameter.value).toFixed(4))
      : newStandardBlockDiameter.value;
    if (!standardBlockBitDiameters.value.includes(newStandardBlockDiameter.value)) {
      standardBlockBitDiameters.value.push(newStandardBlockDiameter.value);
      standardBlockBitDiameters.value.sort((a, b) => a - b);

      if (!isInitialLoad) {
        try {
          await updateSettings({ probe: { 'standard-block': { bitDiameters: standardBlockBitDiameters.value } } });
        } catch (error) {
          console.error('[ProbeDialog] Failed to save standard block bit diameters', JSON.stringify({ error: error.message }));
        }
      }
    }
    newStandardBlockDiameter.value = null;
  }
};

const removeStandardBlockDiameter = async (diameter: number) => {
  const index = standardBlockBitDiameters.value.indexOf(diameter);
  if (index > -1) {
    standardBlockBitDiameters.value.splice(index, 1);

    if (selectedStandardBlockBitDiameter.value === diameter.toString()) {
      selectedStandardBlockBitDiameter.value = standardBlockBitDiameters.value.length > 0
        ? standardBlockBitDiameters.value[0].toString()
        : '6.35';
    }
    if (savedStandardBlockBitDiameter.value === diameter.toString()) {
      savedStandardBlockBitDiameter.value = standardBlockBitDiameters.value.length > 0
        ? standardBlockBitDiameters.value[0].toString()
        : '6.35';
    }

    if (!isInitialLoad) {
      try {
        await updateSettings({
          probe: {
            'standard-block': {
              bitDiameters: standardBlockBitDiameters.value,
              selectedBitDiameter: savedStandardBlockBitDiameter.value
            }
          }
        });
      } catch (error) {
        console.error('[ProbeDialog] Failed to save standard block bit diameters', JSON.stringify({ error: error.message }));
      }
    }
  }
};

const handleStartProbe = async () => {
  if (isAlarmState.value) {
    try {
      // Send soft-reset first
      await api.sendCommand('\x18', { meta: { sourceId: 'client' } });
      // Wait 500ms for controller to process soft-reset
      await new Promise(resolve => setTimeout(resolve, 500));
      // Then send unlock to clear alarm state
      await api.sendCommand('$X', { meta: { sourceId: 'client' } });
    } catch (error) {
      console.error('[Probe] Failed to unlock machine from probe dialog:', error);
    }
    return;
  }

  try {
    const options = {
      probeType: probeType.value,
      probingAxis: probingAxis.value,
      selectedCorner: selectedCorner.value,
      selectedSide: selectedSide.value,
      xDimension: xDimension.value,
      yDimension: yDimension.value,
      rapidMovement: rapidMovement.value,
      aztPlateThickness: aztPlateThickness.value,
      aztPocketSize: aztPocketSize.value,
      probeZFirst: probeZFirst.value,
      centerAxes: centerAxes.value,
      toolDiameter: ballPointDiameter.value || 6,
      zPlunge: zPlunge.value,
      zOffset: zOffset.value,
      selectedBitDiameter: resolveBitDiameter(selectedBitDiameter.value),
      zThickness: zThickness.value,
      xyThickness: xyThickness.value,
      zProbeDistance: zProbeDistance.value,
      edgeDistance: edgeDistance.value,
      retractDistance: retractDistance.value,
      secondProbeDelay: secondProbeDelay.value,
      firstProbeFeedrate: firstProbeFeedrate.value,
      secondProbeFeedrate: secondProbeFeedrate.value,
      ncZeroAirMode: ncZeroAirMode.value,
      standardBlockBitDiameter: resolveBitDiameter(selectedStandardBlockBitDiameter.value)
    };

    console.log('[Probe] Starting probe operation:', options);
    startError.value = '';
    measuredSize.value = null;
    const result = await startProbeOperation(options);
    console.log('[Probe] Probe operation started:', result);
    if (result?.measuredX != null || result?.measuredY != null) {
      measuredSize.value = { axis: options.probingAxis, x: result.measuredX ?? null, y: result.measuredY ?? null };
    }
  } catch (error) {
    console.error('[Probe] Error starting probe:', error);
    startError.value = error instanceof Error ? error.message : String(error);
  }
};
</script>

<style scoped>
:deep(.dialog__content) {
  display: flex;
  flex-direction: column;
  padding: 0;
  flex: 1 1 auto;
  min-height: 0;
  overflow: hidden;
}

.probe-dialog {
  display: flex;
  flex-direction: row;
  flex: 1 1 auto;
  min-height: 0;
  height: 100%;
  overflow: hidden;
  /* The dialog's own corners: the rail's background would square them off. */
  border-radius: 16px;
  color: var(--color-text-primary);
}

.probe-sidebar {
  display: flex;
  flex-direction: column;
  flex-shrink: 0;
  width: 220px;
  border-right: 1px solid var(--color-border);
  background: linear-gradient(180deg,
    color-mix(in srgb, var(--color-surface-muted) 96%, transparent) 0%,
    var(--color-surface-muted) 100%);
  padding: 22px 14px 14px;
  overflow-y: auto;
}

.probe-sidebar__header {
  display: flex;
  flex-direction: column;
  gap: 2px;
  padding: 0 12px 18px;
  margin-bottom: 12px;
  border-bottom: 1px solid var(--color-border);
}

.probe-sidebar__eyebrow {
  font-size: 10px;
  font-weight: 700;
  letter-spacing: 0.14em;
  text-transform: uppercase;
  color: var(--color-accent);
  opacity: 0.85;
}

.probe-sidebar__title {
  font-size: 1.05rem;
  font-weight: 600;
  color: var(--color-text-primary);
  letter-spacing: -0.01em;
}

.probe-sidebar__nav {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.probe-tab {
  display: flex;
  align-items: center;
  gap: 14px;
  width: 100%;
  padding: 12px 14px;
  background: transparent;
  border: none;
  border-radius: 8px;
  color: var(--color-text-secondary);
  font-size: 0.95rem;
  font-weight: 500;
  text-align: left;
  cursor: pointer;
  transition: background 0.15s ease, color 0.15s ease;
}

.probe-tab__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  width: 20px;
  height: 20px;
  color: var(--color-text-secondary);
  opacity: 0.75;
  transition: color 0.15s ease, opacity 0.15s ease;
}

.probe-tab__icon :deep(svg) {
  display: block;
  width: 18px;
  height: 18px;
}

.probe-tab__label {
  flex: 1;
  min-width: 0;
  line-height: 1.25;
}

.probe-tab:hover:not(:disabled) {
  background: color-mix(in srgb, var(--color-text-primary, #fff) 5%, transparent);
  color: var(--color-text-primary);
}

.probe-tab:hover:not(:disabled) .probe-tab__icon,
.probe-tab.active .probe-tab__icon {
  color: var(--color-accent);
  opacity: 1;
}

.probe-tab.active {
  background: linear-gradient(90deg,
    color-mix(in srgb, var(--color-accent) 16%, transparent) 0%,
    color-mix(in srgb, var(--color-accent) 8%, transparent) 100%);
  color: var(--color-text-primary);
  font-weight: 600;
  box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--color-accent) 22%, transparent);
}

.probe-tab:disabled {
  cursor: not-allowed;
}

.probe-tab:disabled:not(.active) {
  opacity: 0.5;
}

.probe-tab__caret {
  flex-shrink: 0;
  width: 6px;
  height: 6px;
  border-radius: 999px;
  background: var(--color-accent);
  box-shadow: 0 0 8px color-mix(in srgb, var(--color-accent) 70%, transparent);
}

.probe-sidebar__footer {
  margin-top: auto;
  padding-top: 14px;
  border-top: 1px solid var(--color-border);
  display: flex;
  justify-content: center;
}

.probe-sidebar__close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 130px;
  min-height: 44px;
  padding: 12px 32px;
  background: var(--gradient-accent, var(--color-accent));
  border: none;
  border-radius: 8px;
  color: #fff;
  font-size: 0.95rem;
  font-weight: 600;
  letter-spacing: 0.01em;
  cursor: pointer;
  box-shadow: 0 2px 8px color-mix(in srgb, var(--color-accent) 25%, transparent);
  transition: filter 0.15s ease, box-shadow 0.15s ease, transform 0.05s ease;
}

.probe-sidebar__close:hover:not(:disabled) {
  filter: brightness(1.08);
  box-shadow: 0 4px 12px color-mix(in srgb, var(--color-accent) 35%, transparent);
}

.probe-sidebar__close:active:not(:disabled) {
  transform: translateY(1px);
}

.probe-sidebar__close:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.probe-main {
  flex: 1 1 auto;
  min-width: 0;
  display: flex;
  flex-direction: column;
}

.probe-main__header {
  flex: 0 0 auto;
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 18px 20px 16px;
  border-bottom: 1px solid var(--color-border);
}

.probe-main__title {
  margin: 0;
  font-size: 1.05rem;
  font-weight: 700;
  color: var(--color-text-primary);
}

.probe-main__instructions {
  margin: 0 0 10px;
  font-size: 0.85rem;
  line-height: 1.45;
  color: var(--color-text-secondary);
}

.probe-header-cards {
  display: grid;
  grid-template-columns: minmax(0, 260px) minmax(0, 1fr);
  gap: 12px;
}

.probe-header-card {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 160px;
  padding: 12px 16px;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: 10px;
}

.probe-coords {
  display: flex;
  flex-direction: column;
  gap: 6px;
  width: 100%;
}

.probe-coords__title {
  margin-bottom: 6px;
  font-size: 0.95rem;
  font-weight: 700;
  letter-spacing: 0.12em;
  text-align: center;
  text-transform: uppercase;
  color: var(--color-text-secondary);
}

.probe-coords__cell {
  display: grid;
  grid-template-columns: 44px 1fr;
  align-items: stretch;
  overflow: hidden;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: 8px;
}

.probe-coords__axis {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 8px 0;
  font-size: 0.82rem;
  font-weight: 700;
  letter-spacing: 0.05em;
  color: var(--color-text-primary);
  background: color-mix(in srgb, var(--color-text-primary) 10%, var(--color-surface));
  border-right: 1px solid var(--color-border);
}

.probe-coords__value {
  display: inline-flex;
  align-items: center;
  justify-content: flex-end;
  padding: 8px 14px;
  font-family: 'JetBrains Mono', 'SF Mono', 'Menlo', monospace;
  font-size: 1.2rem;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
  line-height: 1;
  color: var(--color-accent);
}

/* In the AutoZeroAir panel: the position as one row above the picture, the
   jog pad in the choices column with its step row wrapped to fit. */
.aza__pos .probe-coords { flex-direction: row; align-items: center; gap: 8px; }
/* No title here: X, Y and Z say what the row is, and it only took room. */
.aza__pos .probe-coords__title { display: none; }
.aza__pos .probe-coords__cell { flex: 1 1 0; min-width: 0; grid-template-columns: 34px 1fr; }
.aza__pos .probe-coords__axis { padding: 6px 0; }
.aza__pos .probe-coords__value { padding: 6px 10px; font-size: 1.05rem; }
/* A narrow picture column (portrait): no title, tighter cells, so the whole
   number shows; narrower still, one axis per row. */
@container (max-width: 520px) {
  .aza__pos .probe-coords { gap: 6px; }
  .aza__pos .probe-coords__cell { grid-template-columns: 24px 1fr; }
  .aza__pos .probe-coords__axis { font-size: 0.74rem; }
  .aza__pos .probe-coords__value { padding: 6px 6px; font-size: 0.85rem; }
}
@container (max-width: 330px) {
  .aza__pos .probe-coords { flex-direction: column; align-items: stretch; gap: 4px; }
  .aza__pos .probe-coords__value { font-size: 1rem; padding: 5px 10px; }
}
/* The 3D probe's fields in its panel: closer rows, no stray margins. */
.aza__fields .probe-stepper-field { position: relative; display: block; }
.aza__fields .probe-control-row { gap: 8px; }
.aza__fields .probe-label { margin-bottom: 3px; }
.aza__fields .probe-control-row { margin: 0; }
.aza__fields .probe-help { margin: 0; font-size: 0.76rem; }
/* The Z-Plunge explanation is left out here: the picture shows it, and the column has to fit. */
.aza__fields > .probe-help { display: none; }
/* Center Axes: its name on a row of its own, centred, and the choice across the column under it. */
.aza__fields .probe-control-row--half { width: 100%; }
.aza__fields .probe-control-row--half > .probe-control-group { flex: 1 1 100%; }
/* The column's own spacing sets the rows apart. */
.aza__fields .probe-control-group { margin-bottom: 0; }
.aza__fields .probe-control-row--half .probe-label { display: block; text-align: center; }
.aza__fields .probe-measure-only { margin: 0; padding-top: 6px; }
.aza__fields .probe-hint { margin: 0; }
.aza__jog .probe-jog { width: auto; }
.aza__jog .probe-jog { gap: 6px; }
.aza__jog .probe-jog :deep(.step-control) { flex-wrap: wrap; justify-content: center; row-gap: 6px; }
/* A smaller pad than the header's: the column has to fit without scrolling. */
.aza__jog .probe-jog :deep(.jog-controls-probe .jog-xy) { width: 150px; height: 150px !important; }
.aza__jog .probe-jog :deep(.jog-controls-probe .jog-za-wrapper) { height: 150px; }
.aza__extras .probe-connection-test { margin: 0; gap: 10px; width: auto; }
.aza__extras .probe-connection-test .probe-label { font-size: 0.78rem; font-weight: 600; }
/* A shorter switch than the dialog's usual one: it sits on the picture. */
.aza__extras .switch { width: 38px; height: 22px; }
.aza__extras .switch .slider:before { width: 16px; height: 16px; }
.aza__extras .switch input:checked + .slider:before { transform: translateX(16px); }
/* Off, the switch's track is the colour of the picture behind it: give it its own. */
.aza__extras .switch input:not(:checked) + .slider { background-color: color-mix(in srgb, var(--color-text-secondary) 40%, var(--color-surface)); }

.probe-jog {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  width: 100%;
  min-width: 0;
}

.probe-jog :deep(.jog-a) {
  display: none !important;
}

.probe-main__body--picture {
  /* A picture panel fills the body exactly, so its own column does the scrolling. */
  grid-template-rows: minmax(0, 1fr);
}

.probe-main__body {
  flex: 1 1 auto;
  min-height: 0;
  overflow-y: auto;
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 14px;
  align-items: start;
  padding: 16px 20px;
}

.probe-card {
  display: flex;
  flex-direction: column;
  padding: 14px;
  background: var(--color-surface);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-medium, 8px);
}

.probe-card--preview {
  gap: 10px;
}

.probe-card--preview :deep(.probe-visualizer) {
  height: 300px;
}

/* Portrait screens are tall, so a share of the height left a large empty
   area (65% is ~1250 px on a 1080x1920 kiosk). Use the height the dialog has
   on a landscape 1080 screen, where everything fits at about this width; a
   fixed height also keeps it steady when switching tabs. */
@media (orientation: portrait) {
  :deep(.dialog) {
    height: min(calc(65vh + 50px), 970px) !important;
  }
}

.probe-main__calibrate {
  margin-right: auto;
}

.probe-main__footer {
  flex: 0 0 auto;
  display: flex;
  justify-content: flex-end;
  padding: 12px 20px;
  border-top: 1px solid var(--color-border);
}

.probe-main__error {
  flex: 1;
  align-self: center;
  margin-right: 12px;
  font-size: 0.9rem;
  color: var(--color-danger, #ff6b6b);
}

.probe-coming-soon {
  display: flex;
  align-items: center;
  justify-content: center;
  height: 100%;
  color: var(--color-text-secondary);
}

.probe-coming-soon h2 {
  font-size: 24px;
  font-weight: 500;
}

.probe-control-group--toggle {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 12px;
  width: 100%;
}

.probe-control-group--toggle-left {
  justify-content: flex-start;
}

.probe-control-group--toggle .probe-label {
  margin-bottom: 0;
}

.probe-connection-test {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 12px;
  width: 100%;
  margin-bottom: 12px;
}

.probe-connection-test .probe-label {
  margin-bottom: 0;
}

.probe-control-group--inactive .probe-label {
  color: var(--color-text-secondary);
}

.probe-help {
  margin: 6px 0 0;
  font-size: 0.78rem;
  line-height: 1.4;
  color: var(--color-text-secondary);
}

.probe-hint {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  padding: 10px 12px;
  font-size: 0.85rem;
  line-height: 1.45;
  color: var(--color-text-primary);
  background: color-mix(in srgb, var(--color-accent) 8%, var(--color-surface));
  border: 1px solid color-mix(in srgb, var(--color-accent) 25%, transparent);
  border-radius: 8px;
}

.probe-hint__icon {
  flex-shrink: 0;
  width: 16px;
  height: 16px;
  margin-top: 2px;
  color: var(--color-accent);
}

.probe-hint strong {
  font-weight: 600;
}

/* A result, not an instruction: solid accent so it stands out. */
.probe-hint--result {
  margin-top: 4px;
  color: #fff;
  background: var(--color-accent);
  border-color: var(--color-accent);
}

.probe-hint--result .probe-hint__icon {
  color: inherit;
}

.probe-control-row {
  display: flex;
  gap: 12px;
}

.probe-control-row > .probe-control-group {
  flex: 1 1 0;
  min-width: 0;
}

.probe-control-row--half {
  justify-content: center;
}

.probe-control-row--half > .probe-control-group {
  flex: 0 1 calc(50% - 6px);
}

.probe-control-row--half .probe-label {
  text-align: center;
}

.probe-control-row + .probe-help {
  margin: -6px 0 12px;
}

.probe-control-group {
  margin-bottom: 12px;
}

.probe-control-group .switch {
  margin-top: 4px;
}

.probe-control-group--align-right {
  display: flex;
  flex-direction: column;
  align-items: flex-end;
}

.probe-control-group--align-right .switch {
  margin-top: auto;
}

.probe-label {
  display: block;
  margin-bottom: 4px;
  font-size: 0.85rem;
  font-weight: 600;
  color: var(--color-text-primary);
}

.probe-input,
.probe-select {
  width: 100%;
  padding: 6px 10px;
  font-size: 0.9rem;
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  transition: border-color 0.2s ease;
  text-align: right;
}

.probe-input:focus,
.probe-select:focus {
  outline: none;
  border-color: var(--color-accent);
}

.probe-input--error {
  border-color: #ff6b6b !important;
}

.probe-input--error:focus {
  border-color: #ff6b6b !important;
}

.probe-input[type="number"] {
  -moz-appearance: textfield;
  text-align: right;
}

.probe-input::-webkit-outer-spin-button,
.probe-input::-webkit-inner-spin-button {
  -webkit-appearance: none;
  margin: 0;
}

.probe-input-with-unit {
  display: flex;
  align-items: center;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  transition: border-color 0.2s ease, opacity 0.2s ease;
}

.probe-input-with-unit:focus-within {
  border-color: var(--color-accent);
}

.probe-input-with-unit:has(.probe-input--error) {
  border-color: #ff6b6b;
}

.probe-input-with-unit:has(.probe-input:disabled) {
  opacity: 0.6;
}

.probe-input-with-unit .probe-input {
  flex: 1;
  min-width: 0;
  background: transparent;
  border: none;
  border-radius: 0;
}

.probe-input-wrapper {
  position: relative;
}

.probe-unit {
  padding: 0 10px 0 2px;
  font-size: 0.85rem;
  color: var(--color-text-secondary);
  white-space: nowrap;
}

.probe-error {
  display: block;
  margin-top: 4px;
  font-size: 0.85rem;
  color: #ff6b6b;
}

.probe-error-tooltip {
  position: absolute;
  bottom: calc(100% + 8px);
  left: 0;
  background: #ff6b6b;
  color: white;
  padding: 6px 10px;
  border-radius: 4px;
  font-size: 0.8rem;
  white-space: nowrap;
  z-index: 1000;
  pointer-events: none;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.2);
}

.probe-error-tooltip::after {
  content: '';
  position: absolute;
  top: 100%;
  left: 12px;
  border: 5px solid transparent;
  border-top-color: #ff6b6b;
}

.probe-dialog__footer {
  display: flex;
  justify-content: center;
  gap: 12px;
  padding: 20px 10px 20px 10px;
}

.probe-dialog__btn {
  padding: 10px 24px;
  border-radius: var(--radius-small);
  font-size: 0.95rem;
  font-weight: 600;
  cursor: pointer;
  transition: all 0.2s ease;
  border: 1px solid var(--color-border);
}

.probe-dialog__btn--secondary {
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
}

.probe-dialog__btn--secondary:hover {
  background: var(--color-surface);
  border-color: var(--color-accent);
}

.probe-dialog__btn--secondary:disabled {
  opacity: 0.5;
  cursor: not-allowed;
  pointer-events: none;
}

.probe-dialog__btn--primary {
  background: var(--gradient-accent);
  color: white;
  border-color: var(--color-accent);
}

.probe-dialog__btn--primary:hover {
  transform: translateY(-1px);
  box-shadow: 0 4px 12px rgba(26, 188, 156, 0.3);
}

.probe-dialog__btn--primary:disabled {
  background: var(--color-surface-muted);
  color: var(--color-text-muted);
  border-color: var(--color-border);
  cursor: not-allowed;
  opacity: 0.5;
}

.probe-dialog__btn--primary:disabled:hover {
  transform: none;
  box-shadow: none;
}

/* Toggle switch styles */
.switch {
  position: relative;
  display: inline-block;
  width: 50px;
  height: 24px;
}

.switch input {
  opacity: 0;
  width: 0;
  height: 0;
}

.slider {
  position: absolute;
  cursor: pointer;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background-color: var(--color-surface-muted);
  transition: 0.3s;
  border-radius: 24px;
}

.slider:before {
  position: absolute;
  content: "";
  height: 18px;
  width: 18px;
  left: 3px;
  bottom: 3px;
  background-color: white;
  transition: 0.3s;
  border-radius: 50%;
}

input:checked + .slider {
  background-color: var(--color-accent);
}

input:not(:checked) + .slider {
  background-color: var(--color-surface-muted);
}

input:checked + .slider:before {
  transform: translateX(26px);
}

input:disabled + .slider {
  opacity: 0.5;
  cursor: not-allowed;
}

/* Custom Dropdown Styles */
.custom-dropdown {
  position: relative;
  width: 100%;
}

.custom-dropdown__trigger {
  display: flex;
  align-items: center;
  justify-content: space-between;
  width: 100%;
  padding: 6px 10px;
  font-size: 0.9rem;
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  cursor: pointer;
  transition: border-color 0.2s ease;
  text-align: right;
}

.custom-dropdown__trigger:hover:not(.custom-dropdown__trigger--disabled) {
  border-color: var(--color-accent);
}

.custom-dropdown__trigger--disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.custom-dropdown--open .custom-dropdown__trigger {
  border-color: var(--color-accent);
}

.custom-dropdown__value {
  flex: 1;
  text-align: right;
}

.custom-dropdown__arrow {
  margin-left: 8px;
  font-size: 0.7rem;
  transition: transform 0.2s ease;
}

.custom-dropdown--open .custom-dropdown__arrow {
  transform: rotate(180deg);
}

.custom-dropdown__menu {
  position: absolute;
  top: calc(100% + 4px);
  left: 0;
  right: 0;
  max-height: 300px;
  overflow-y: auto;
  background: var(--color-surface-muted);
  border: 1px solid var(--color-accent);
  border-radius: var(--radius-small);
  box-shadow: 0 4px 12px rgba(0, 0, 0, 0.15);
  z-index: 1000;
}

.custom-dropdown__item {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 12px;
  cursor: pointer;
  transition: background 0.2s ease;
}

.custom-dropdown__item:hover:not(.custom-dropdown__item--input) {
  background: var(--color-surface);
}

.custom-dropdown__item--selected {
  background: var(--color-surface);
  color: var(--color-accent);
  font-weight: 600;
}

.custom-dropdown__item--input {
  cursor: default;
  padding: 10px 12px;
  background: var(--color-surface);
}

.custom-dropdown__item-spacer {
  width: 20px;
  flex-shrink: 0;
}

.custom-dropdown__item-text {
  flex: 1;
  text-align: right;
}

.custom-dropdown__remove {
  display: flex;
  align-items: center;
  justify-content: center;
  width: 20px;
  height: 20px;
  padding: 0;
  font-size: 1.2rem;
  font-weight: bold;
  line-height: 1;
  color: var(--color-accent);
  background: transparent;
  border: none;
  border-radius: 3px;
  cursor: pointer;
  transition: all 0.2s ease;
  flex-shrink: 0;
}

.custom-dropdown__remove:hover {
  background: var(--color-accent);
  color: white;
}

.custom-dropdown__divider {
  height: 1px;
  background: var(--color-border);
  margin: 4px 0;
}

.custom-dropdown__input {
  flex: 1;
  padding: 6px 10px;
  font-size: 0.9rem;
  background: var(--color-surface-muted);
  color: var(--color-text-primary);
  border: 1px solid var(--color-border);
  border-radius: var(--radius-small);
  transition: border-color 0.2s ease;
  text-align: left;
}

.custom-dropdown__input:focus {
  outline: none;
  border-color: var(--color-accent);
}

.custom-dropdown__input::placeholder {
  color: var(--color-text-muted);
}

.custom-dropdown__input[type="number"] {
  -moz-appearance: textfield;
}

.custom-dropdown__input::-webkit-outer-spin-button,
.custom-dropdown__input::-webkit-inner-spin-button {
  -webkit-appearance: none;
  margin: 0;
}

.custom-dropdown__add-btn {
  padding: 6px 12px;
  font-size: 0.9rem;
  font-weight: 600;
  background: var(--color-accent);
  color: white;
  border: 1px solid var(--color-accent);
  border-radius: var(--radius-small);
  cursor: pointer;
  transition: all 0.2s ease;
  white-space: nowrap;
  flex-shrink: 0;
}

.custom-dropdown__add-btn:hover:not(:disabled) {
  transform: translateY(-1px);
  box-shadow: 0 2px 6px rgba(26, 188, 156, 0.3);
}

.custom-dropdown__add-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
  background: var(--color-surface-muted);
  color: var(--color-text-muted);
  border-color: var(--color-border);
}
</style>
