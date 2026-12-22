(() => {
  const diagram = document.querySelector("#simulation-diagram");
  const playButton = document.querySelector("#play-simulation");
  const pauseButton = document.querySelector("#pause-simulation");
  const nextButton = document.querySelector("#next-simulation");
  const restartButton = document.querySelector("#restart-simulation");
  if (!diagram || !playButton || !pauseButton || !nextButton || !restartButton) return;

  const steps = [
    { title: "The Coordinator receives the objective", description: "A new run begins with one objective. The scheduler starts the Coordinator.", from: "coordinator", to: "team", type: "Objective", task: "Write a short technical article about .NET.", message: "Create a short technical article about building AI applications with .NET." },
    { title: "Research is assigned", description: "The Coordinator creates a task for the Researcher and publishes the assignment on the board.", from: "coordinator", to: "researcher", type: "Assignment", task: "Research task assigned", message: "Research provider-neutral AI APIs for .NET." },
    { title: "Writing work is opened", description: "A second task is left open. An eligible agent can claim it instead of waiting for a direct assignment.", from: "coordinator", to: "team", type: "Task opened", task: "Open writing task", message: "Draft and revise the technical article. This task is open for an agent to claim." },
    { title: "Writer claims the task", description: "Writer claims the open work. Atomic ownership means only one agent can claim that task.", from: "writer", to: "coordinator", type: "Task claimed", task: "Writer owns the writing task", message: "I claimed the writing task and will start a draft." },
    { title: "Writer asks Researcher directly", description: "Writer needs technical context and addresses a question to Researcher through the Blackboard.", from: "writer", to: "researcher", type: "Question", task: "Writing task · research findings needed", message: "Which .NET abstractions should I introduce in the article?" },
    { title: "Researcher shares findings with Writer", description: "Researcher answers Writer directly. The Coordinator does not need to relay the message.", from: "researcher", to: "writer", type: "Finding", task: "Writing task · research findings received", message: "Microsoft.Extensions.AI provides IChatClient for model access. Microsoft Agent Framework adds sessions and tool calling." },
    { title: "Research task completes", description: "Researcher completes its owned research task. The result remains part of the shared run state.", from: "researcher", to: "coordinator", type: "Task completed", task: "Research complete", message: "Research task completed with the findings posted for Writer." },
    { title: "Writer submits a draft for review", description: "Writer uses the findings and sends a draft to Reviewer through the shared board.", from: "writer", to: "reviewer", type: "Artifact", task: "Writing task · first draft", message: "Draft shared with Reviewer for feedback." },
    { title: "Reviewer requests a correction", description: "Reviewer replies to Writer with a specific change request linked to the draft.", from: "reviewer", to: "writer", type: "Review", task: "Writing task · revision requested", message: "Add a concrete tool-calling example and explain how to test it offline." },
    { title: "Writer submits the improved draft", description: "Writer revises the article and posts the new version for another review.", from: "writer", to: "reviewer", type: "Artifact", task: "Writing task · revised draft", message: "Updated draft now includes a tool-calling example and an offline testing note." },
    { title: "Reviewer approves and informs the team", description: "Reviewer publishes an approval addressed to both Writer and Coordinator.", from: "reviewer", to: "writer", alsoTo: "coordinator", type: "Decision", task: "Writing task · approved", message: "The revised article is approved. Coordinator, the final draft is ready." },
    { title: "Writer completes and delivers the result", description: "Writer completes the writing task and sends the approved article to Coordinator.", from: "writer", to: "coordinator", type: "Task completed", task: "Writing task complete · approved result delivered", message: "The approved article is complete and ready for the final response." },
    { title: "Coordinator submits the final result", description: "Once all tasks are complete, Coordinator submits the Swarm's final output.", from: "coordinator", to: "team", type: "Final output", task: "All tasks complete", message: "The approved technical article is ready. Swarm run completed." }
  ];
  const agentNames = {
    coordinator: "Coordinator",
    researcher: "Researcher",
    writer: "Writer",
    reviewer: "Reviewer"
  };
  const feed = document.querySelector("#message-feed");
  const status = document.querySelector("#simulation-status");
  const taskCount = document.querySelector("#task-count");
  const stepCounter = document.querySelector("#step-counter");
  const stepTitle = document.querySelector("#step-title");
  const stepDescription = document.querySelector("#step-description");
  const progress = document.querySelector("#step-progress");
  const boardTask = document.querySelector("#board-task");
  const messageType = document.querySelector("#message-type");
  const messageFrom = document.querySelector("#message-from");
  const messageTo = document.querySelector("#message-to");
  const messageTask = document.querySelector("#message-task");
  const wireLayer = diagram.querySelector(".simulation-wires");
  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
  let currentStep = -1;
  let timer = null;
  let playing = false;

  const clearTimer = () => {
    if (timer !== null) {
      window.clearTimeout(timer);
      timer = null;
    }
  };
  const setPlaying = (value) => {
    playing = value;
    playButton.disabled = value;
    pauseButton.disabled = !value;
    status.textContent = value ? "Playing scripted simulation" : currentStep >= steps.length - 1 ? "Simulation complete" : currentStep >= 0 ? "Paused" : "Ready to begin";
  };
  const renderFeed = (step, index) => {
    if (!feed) return;
    feed.querySelector(".feed-empty")?.remove();
    const item = document.createElement("li");
    const time = document.createElement("time");
    time.textContent = String(index + 1).padStart(2, "0");
    const text = document.createElement("span");
    text.className = "feed-message";
    text.textContent = agentNames[step.from] + " → " + (step.alsoTo ? agentNames[step.to] + " and " + agentNames[step.alsoTo] : step.to === "team" ? "team" : agentNames[step.to]) + ": " + step.message;
    item.append(time, text);
    feed.append(item);
    while (feed.children.length > 5) feed.firstElementChild.remove();
    feed.scrollTop = feed.scrollHeight;
  };
  const drawConnections = (step) => {
    if (!wireLayer) return;
    wireLayer.replaceChildren();
    if (!step) return;
    const bounds = diagram.getBoundingClientRect();
    if (!bounds.width || !bounds.height) return;
    wireLayer.setAttribute("viewBox", "0 0 " + bounds.width + " " + bounds.height);
    const board = document.querySelector("#sim-board").getBoundingClientRect();
    const center = { x: board.left + board.width / 2 - bounds.left, y: board.top + board.height / 2 - bounds.top };
    const source = diagram.querySelector('[data-agent="' + step.from + '"]')?.getBoundingClientRect();
    if (source) addWire(source, center, "outbound");
    const targetKey = step.to === "team" ? null : step.to;
    const target = targetKey ? diagram.querySelector('[data-agent="' + targetKey + '"]')?.getBoundingClientRect() : null;
    if (target) addWire(center, target, "inbound");
    if (step.alsoTo) {
      const other = diagram.querySelector('[data-agent="' + step.alsoTo + '"]')?.getBoundingClientRect();
      if (other) addWire(center, other, "inbound");
    }
    function addWire(startRect, end, kind) {
      const start = "width" in startRect
        ? { x: startRect.left + startRect.width / 2 - bounds.left, y: startRect.top + startRect.height / 2 - bounds.top }
        : startRect;
      const endPoint = "width" in end
        ? { x: end.left + end.width / 2 - bounds.left, y: end.top + end.height / 2 - bounds.top }
        : end;
      const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
      path.setAttribute("d", "M " + start.x + " " + start.y + " L " + endPoint.x + " " + endPoint.y);
      path.setAttribute("class", "sim-wire " + kind);
      wireLayer.append(path);
    }
  };
  const advance = () => {
    clearTimer();
    currentStep += 1;
    const step = steps[currentStep];
    if (!step) {
      setPlaying(false);
      return;
    }
    stepCounter.textContent = "Step " + (currentStep + 1) + " of " + steps.length;
    stepTitle.textContent = step.title;
    stepDescription.textContent = step.description;
    boardTask.textContent = step.task;
    messageType.textContent = step.type;
    messageFrom.textContent = agentNames[step.from];
    messageTo.textContent = step.alsoTo ? agentNames[step.to] + " and " + agentNames[step.alsoTo] : step.to === "team" ? "All agents" : agentNames[step.to];
    messageTask.textContent = step.task;
    taskCount.textContent = "Tasks " + (currentStep >= 12 ? 2 : currentStep >= 6 ? 1 : 0) + "/2 complete";
    progress.style.width = ((currentStep + 1) / steps.length * 100) + "%";
    diagram.querySelectorAll(".sim-agent").forEach((agent) => {
      const active = agent.dataset.agent === step.from;
      const recipient = agent.dataset.agent === step.to || agent.dataset.agent === step.alsoTo;
      agent.classList.toggle("is-active", active);
      agent.classList.toggle("is-recipient", recipient && !active);
      agent.querySelector(".agent-state").textContent = active ? "Active" : recipient ? "Waiting · addressed" : "Waiting";
    });
    renderFeed(step, currentStep);
    drawConnections(step);
    if (playing) {
      if (currentStep === steps.length - 1) setPlaying(false);
      else timer = window.setTimeout(advance, reducedMotion.matches ? 2400 : 1850);
    } else {
      setPlaying(false);
    }
  };
  const pause = () => {
    clearTimer();
    setPlaying(false);
  };
  const restart = () => {
    clearTimer();
    setPlaying(false);
    currentStep = -1;
    status.textContent = "Ready to begin";
    if (feed) {
      feed.replaceChildren();
      const empty = document.createElement("li");
      empty.className = "feed-empty";
      empty.textContent = "Messages will appear as the simulation advances.";
      feed.append(empty);
    }
    stepCounter.textContent = "Step 0 of " + steps.length;
    stepTitle.textContent = "Ready when you are";
    stepDescription.textContent = "Start the simulation to see how agents share work through the Blackboard.";
    boardTask.textContent = "Tasks and messages appear here";
    taskCount.textContent = "Tasks 0/2 complete";
    messageType.textContent = "No message yet";
    messageFrom.textContent = "—";
    messageTo.textContent = "—";
    messageTask.textContent = "—";
    progress.style.width = "0";
    diagram.querySelectorAll(".sim-agent").forEach((agent) => {
      agent.classList.remove("is-active", "is-recipient");
      agent.querySelector(".agent-state").textContent = "Waiting";
    });
    drawConnections(null);
  };

  playButton.addEventListener("click", () => {
    if (currentStep >= steps.length - 1) restart();
    setPlaying(true);
    advance();
  });
  pauseButton.addEventListener("click", pause);
  nextButton.addEventListener("click", () => {
    clearTimer();
    setPlaying(false);
    advance();
  });
  restartButton.addEventListener("click", restart);
  document.addEventListener("visibilitychange", () => {
    if (document.hidden && playing) pause();
  });
  window.addEventListener("resize", () => drawConnections(steps[currentStep]));
  if ("ResizeObserver" in window) new ResizeObserver(() => drawConnections(steps[currentStep])).observe(diagram);
})();
