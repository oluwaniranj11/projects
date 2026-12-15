"use client";

import { useState } from "react";
import { EditorialHomepage } from "@/components/EditorialHomepage";
import { StudioWorkspace } from "@/components/StudioWorkspace";
import type { TierPlan } from "@/types/recap";

export default function HomePage() {
  const [plan, setPlan] = useState<TierPlan>("free");
  const [autoSampleSignal, setAutoSampleSignal] = useState(0);

  const handleEnterStudio = (loadSample = false) => {
    const el = document.getElementById("studio");
    if (el) {
      el.scrollIntoView({ behavior: "smooth", block: "start" });
    }
    if (loadSample) {
      setAutoSampleSignal((n) => n + 1);
    }
  };

  return (
    <main className="min-h-screen bg-[#0B0B0D] text-[#F2EFE9]">
      <EditorialHomepage
        onEnterStudio={handleEnterStudio}
        selectedPlan={plan}
        onSelectPlan={setPlan}
      />
      <StudioWorkspace
        plan={plan}
        onChangePlan={setPlan}
        autoSampleSignal={autoSampleSignal}
      />
    </main>
  );
}
